using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace InsightwareLoader
{
    // Finds the R.E.P.O. game folder: Steam registry + libraryfolders.vdf scan,
    // with a fallback to a manually picked path (resilient to folder naming).
    public static class GameLocator
    {
        public static string? FindViaSteam()
        {
            string? steam = SteamPath();
            if (steam == null)
                return null;

            var candidates = new List<string>();

            foreach (string library in Libraries(steam))
            {
                string common = Path.Combine(library, "steamapps", "common");
                if (!Directory.Exists(common))
                    continue;

                try
                {
                    foreach (string dir in Directory.GetDirectories(common))
                    {
                        if (Normalize(Path.GetFileName(dir)) == "repo")
                        {
                            candidates.Add(dir);
                            // Exact Steam name first.
                            if (Path.GetFileName(dir).Equals("R.E.P.O.", StringComparison.OrdinalIgnoreCase))
                                return dir;
                        }
                    }
                }
                catch
                {
                    // A library without read access is just skipped.
                }
            }

            // Prefer a folder that actually looks like the game.
            foreach (string c in candidates)
                if (LooksLikeGame(c))
                    return c;

            return candidates.Count > 0 ? candidates[0] : null;
        }

        public static bool LooksLikeGame(string dir)
        {
            try
            {
                if (!Directory.Exists(dir))
                    return false;

                string[] exes = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly);
                return exes.Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static string Normalize(string name)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in name.ToLowerInvariant())
                if (char.IsLetterOrDigit(ch))
                    sb.Append(ch);
            return sb.ToString();
        }

        private static string? SteamPath()
        {
            foreach (RegistryKey root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try
                {
                    using (RegistryKey? key = root.OpenSubKey(@"Software\Valve\Steam"))
                    {
                        if (key?.GetValue("SteamPath") is string p && Directory.Exists(p))
                            return p;
                    }
                }
                catch
                {
                    // Registry access can fail on locked-down systems.
                }
            }
            return null;
        }

        private static IEnumerable<string> Libraries(string steam)
        {
            yield return steam;

            // yield is not allowed inside try-catch, so the vdf scan is a
            // separate non-iterator method that never throws.
            foreach (string p in ReadLibraryFolders(steam))
                yield return p;
        }

        private static string[] ReadLibraryFolders(string steam)
        {
            try
            {
                string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(vdf))
                    return Array.Empty<string>();

                var found = new List<string>();
                // VDF escapes backslashes: "C:\\Program Files (x86)\\Steam".
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                {
                    string path = m.Groups[1].Value.Replace("\\\\", "\\");
                    if (Directory.Exists(path))
                        found.Add(path);
                }
                return found.ToArray();
            }
            catch
            {
                // Unreadable vdf: the default library is still covered.
                return Array.Empty<string>();
            }
        }
    }
}
