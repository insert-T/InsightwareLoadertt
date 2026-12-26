using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace InsightwareLoader
{
    public sealed class InstallReport
    {
        public int Files;
        public long Bytes;
    }

    // Installs the loader's distribution repository into the game root:
    // downloads the repo zip (codeload, no API keys), writes every file
    // preserving relative paths, records a manifest for exact uninstall.
    // The repo to ship from is configured by the three constants below.
    public static class Installer
    {
        public const string ManifestName = ".insightware_manifest.json";

        // ============================================================
        // DISTRIBUTION SOURCE (edit these to point at your repo)
        // ============================================================

        public const string Owner = "insert-T";
        public const string Repo = "IWfkkpIIIsOPRMASCHtRYDYDahaKKKF22";
        public const string Branch = "main";

        public static string SourceLabel
        {
            get { return "github.com/" + Owner + "/" + Repo; }
        }

        private static string ZipUrl
        {
            get { return "https://codeload.github.com/" + Owner + "/" + Repo + "/zip/refs/heads/" + Branch; }
        }

        // Repo files that must not land in the game root (case-insensitive).
        private static readonly string[] ExcludedFiles =
        {
            ".gitignore",
            "readme.md",
            "license",
            "repconfigs.txt",
            "add_files_here.txt"
        };

        private static readonly string[] ExcludedPrefixes =
        {
            ".github/",
            ".git/"
        };

        private static bool IsExcluded(string rel)
        {
            string n = rel.Replace('\\', '/').ToLowerInvariant();
            if (ExcludedPrefixes.Any(n.StartsWith))
                return true;
            return ExcludedFiles.Contains(n);
        }

        // ============================================================
        // MANIFEST
        // ============================================================

        public sealed class ManifestData
        {
            public string InstalledAt { get; set; } = "";
            public string Version { get; set; } = "";
            public int Count { get; set; }
            public List<string> Files { get; set; } = new List<string>();
        }

        public static ManifestData? ReadManifest(string gameRoot)
        {
            try
            {
                string p = Path.Combine(gameRoot, ManifestName);
                if (!File.Exists(p))
                    return null;
                return JsonSerializer.Deserialize<ManifestData>(File.ReadAllText(p));
            }
            catch
            {
                return null;
            }
        }

        // ============================================================
        // INSTALL (repo zip -> game root)
        // ============================================================

        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(60)
        };

        static Installer()
        {
            try
            {
                Http.DefaultRequestHeaders.UserAgent.ParseAdd("InsightwareLoader/1.0");
            }
            catch
            {
                // Not critical for codeload.
            }
        }

        public static async Task<InstallReport> InstallFromRepoAsync(
            string gameRoot,
            IProgress<string> log,
            IProgress<(string file, double pct)> progress)
        {
            log.Report("Загрузка сборки: " + ZipUrl);
            byte[] zipBytes;
            try
            {
                zipBytes = await Http.GetByteArrayAsync(ZipUrl);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                throw new InvalidOperationException(
                    "Репозиторий пуст или недоступен (" + SourceLabel + ", ветка " + Branch +
                    "). Запушь файлы мода и попробуй снова.");
            }
            log.Report("Загружено " + (zipBytes.Length / 1048576.0).ToString("0.##") + " MB, распаковка…");

            // Read all (name, bytes) entries out of the zip first.
            var entries = new List<(string rel, byte[] data)>();
            using (var ms = new MemoryStream(zipBytes))
            using (var archive = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry e in archive.Entries)
                {
                    if (string.IsNullOrEmpty(e.Name))
                        continue; // directory marker

                    string full = e.FullName.Replace('\\', '/');
                    int cut = full.IndexOf('/');
                    if (cut < 0 || cut == full.Length - 1)
                        continue; // top-level file or trailing slash

                    string rel = full.Substring(cut + 1);
                    if (rel.Length == 0 || IsExcluded(rel))
                        continue;

                    using (var es = e.Open())
                    using (var buf = new MemoryStream())
                    {
                        es.CopyTo(buf);
                        entries.Add((rel, buf.ToArray()));
                    }
                }
            }

            if (entries.Count == 0)
                throw new InvalidOperationException(
                    "В репозитории нет устанавливаемых файлов. Проверь " + Owner + "/" + Repo + " и ветку " + Branch + ".");

            log.Report("Файлов к установке: " + entries.Count);

            var report = new InstallReport();
            var manifest = new ManifestData
            {
                InstalledAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                Count = entries.Count
            };
            var stamp = new StringBuilder();
            string rootFull = Path.GetFullPath(gameRoot);

            for (int i = 0; i < entries.Count; i++)
            {
                string rel = entries[i].rel;
                string dest = Path.GetFullPath(Path.Combine(gameRoot, rel));

                // Never write outside the game root, whatever the zip holds.
                if (!dest.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                {
                    log.Report("Пропущен (вне корня игры): " + rel);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.WriteAllBytes(dest, entries[i].data);

                report.Files++;
                report.Bytes += entries[i].data.Length;
                manifest.Files.Add(rel);
                stamp.Append(rel).Append(':')
                     .Append(Convert.ToHexString(SHA256.HashData(entries[i].data)))
                     .Append(';');

                progress.Report((rel, (i + 1) * 100.0 / entries.Count));
            }

            manifest.Version = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(stamp.ToString())))[..8];

            File.WriteAllText(
                Path.Combine(gameRoot, ManifestName),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

            log.Report("Манифест записан: " + ManifestName + " (" + manifest.Files.Count + " файлов), сборка " + manifest.Version);
            return report;
        }

        // ============================================================
        // UNINSTALL (manifest-driven, touches nothing else)
        // ============================================================

        public static Task<int> UninstallAsync(string gameRoot, IProgress<string> log)
        {
            return Task.Run(() =>
            {
                ManifestData? mf = ReadManifest(gameRoot);
                if (mf == null)
                    throw new InvalidOperationException("Мод не установлен (манифест не найден).");

                string rootFull = Path.GetFullPath(gameRoot);
                int deleted = 0;

                foreach (string rel in mf.Files)
                {
                    string p = Path.GetFullPath(Path.Combine(gameRoot, rel));
                    if (!p.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (File.Exists(p))
                    {
                        File.Delete(p);
                        deleted++;
                        log.Report("Удалён: " + rel);
                        PruneEmptyDirs(rootFull, Path.GetDirectoryName(p)!);
                    }
                }

                string manifestPath = Path.Combine(gameRoot, ManifestName);
                if (File.Exists(manifestPath))
                {
                    File.Delete(manifestPath);
                    log.Report("Манифест удалён.");
                }

                return deleted;
            });
        }

        // Removes directories that became empty, up to (but not including) the game root.
        private static void PruneEmptyDirs(string rootDir, string dir)
        {
            try
            {
                while (true)
                {
                    if (string.IsNullOrEmpty(dir) ||
                        dir.Length <= rootDir.Length ||
                        !dir.StartsWith(rootDir, StringComparison.OrdinalIgnoreCase))
                        break;

                    if (Directory.EnumerateFileSystemEntries(dir).Any())
                        break;

                    Directory.Delete(dir);
                    dir = Path.GetDirectoryName(dir)!;
                }
            }
            catch
            {
                // Best effort only.
            }
        }

        // ============================================================
        // BEPINEX CLEANUP OFFER
        // ============================================================

        public sealed class BepState
        {
            public bool Found;
            public int Mods;
            public string Dir = "";
            public List<string> Targets = new List<string>();
        }

        public static BepState DetectBepInEx(string gameRoot)
        {
            var st = new BepState();
            string dir = Path.Combine(gameRoot, "BepInEx");
            if (!Directory.Exists(dir))
                return st;

            st.Found = true;
            st.Dir = dir;
            st.Targets.Add(dir);
            try
            {
                string plugins = Path.Combine(dir, "plugins");
                if (Directory.Exists(plugins))
                    st.Mods = Directory.EnumerateFiles(plugins, "*.dll", SearchOption.AllDirectories).Count();
            }
            catch
            {
                st.Mods = 0;
            }

            foreach (string name in new[] { "winhttp.dll", "doorstop_config.ini", ".doorstop_enable" })
            {
                string f = Path.Combine(gameRoot, name);
                if (File.Exists(f))
                {
                    st.Targets.Add(f);
                }
            }
            return st;
        }

        public static Task<int> RemoveBepInExAsync(string gameRoot, IProgress<string> log)
        {
            return Task.Run(() =>
            {
                BepState st = DetectBepInEx(gameRoot);
                int removed = 0;

                foreach (string t in st.Targets)
                {
                    try
                    {
                        if (Directory.Exists(t))
                        {
                            Directory.Delete(t, recursive: true);
                            log.Report("Удалена папка: " + Path.GetFileName(t));
                            removed++;
                        }
                        else if (File.Exists(t))
                        {
                            File.Delete(t);
                            log.Report("Удалён файл: " + Path.GetFileName(t));
                            removed++;
                        }
                    }
                    catch (Exception ex)
                    {
                        log.Report("Не удалось удалить " + t + ": " + ex.Message);
                    }
                }

                return removed;
            });
        }
    }
}
