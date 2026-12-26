using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace InsightwareLoader
{
    public sealed class LicenseCheck
    {
        public bool Exists;
        public bool Revoked;
        public string Mode = "";        // L / D / F
        public long DurationDays;       // Mode D
        public long FixedUnix;          // Mode F
        public long ServerUnix;
        public string Error = "";

        public bool Ok
        {
            get { return Exists && !Revoked && Error.Length == 0; }
        }

        public string KindLabel
        {
            get
            {
                if (!Exists) return "";
                if (Mode == "L") return "Lifetime";
                if (Mode == "D") return DurationDays + " дн. с привязки";
                if (Mode == "F")
                {
                    var f = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                        .AddSeconds(FixedUnix).ToLocalTime();
                    return "до " + f.ToString("dd.MM.yyyy");
                }
                return "Ключ найден";
            }
        }
    }

    // Mirrors the in-game verification read path: fetch the signed registry
    // (GitHub API fresh copy, raw CDN fallback), verify its RSA-2048/SHA-256
    // signature with the embedded PUBLIC key, and look up the key hash.
    // Binding is NOT done here — the embedded write token lives only in the
    // game; the loader hands the key to the game and the game binds itself.
    public static class LicenseClient
    {
        public const string HandoffFile = ".insightware_handoff.dat";

        private const string GITHUB_OWNER = "insert-T";
        private const string LICENSE_REPO = "Insightware-License";
        private const string BRANCH = "main";
        private const string REGISTRY_PATH = "registry.dat";

        private static readonly string RegPublicModulus =
            "2fGaQj1nGC+lxvMK3ZwQdiWrpdTEeivyKaRUGyps/odErqpDNB0CZg5lo0N1k9i1ePZFa9msIMKu/BnI6QFl/CkmchZwp3akwi53qlBpjOT+9ZsORJNUW9m19Y1j42At69yuC952A0Vt/TwGzh23epd2gA4UxrAdbsOVbfUKWIH7UDNMyNIW7CFqCDgnlVVpjfioxrxyU2Sol4vd1KjJ6Rfk3fSNK7UC7lDffaIGjG3eDzxFSROZFMI4q+drkFuDOxoHsksWJMhCzVCjnfLKpITWrmK5v9IKmUnsQOyyqwQSfDptDV27Q4H3h+kIEUPRu0yCqv7L0XsC5gSqMNLHRw==";
        private static readonly string RegPublicExponent = "AQAB";

        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(20)
        };

        static LicenseClient()
        {
            try
            {
                Http.DefaultRequestHeaders.UserAgent.ParseAdd("InsightwareLoader/1.0");
            }
            catch
            {
                // UA header is required by the GitHub API but is not critical.
            }
        }

        // ------------------------------------------------------------
        // Key helpers (identical to the in-game runtime)
        // ------------------------------------------------------------

        public static string NormalizeKey(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            string key = value.Trim('\uFEFF', ' ', '\t', '\r', '\n').ToUpperInvariant();
            key = key.Replace(" ", "").Replace("\r", "").Replace("\n", "").Replace("\t", "");

            // Compact form PREFIXXXXXXXXXXXXXXXXX (2-4 letters + 16 chars).
            if (key.IndexOf('-') < 0 && key.Length >= 18 && key.Length <= 20)
            {
                int prefixLen = key.Length - 16;
                bool letters = true;
                for (int i = 0; i < prefixLen; i++)
                    if (key[i] < 'A' || key[i] > 'Z') letters = false;
                if (letters)
                {
                    string p = key.Substring(prefixLen);
                    key = key.Substring(0, prefixLen) + "-" + p.Substring(0, 4) + "-" +
                          p.Substring(4, 4) + "-" + p.Substring(8, 4) + "-" + p.Substring(12, 4);
                }
            }
            return key;
        }

        public static bool IsValidFormat(string value)
        {
            string[] g = NormalizeKey(value).Split('-');
            if (g.Length != 5 || g[0].Length < 2 || g[0].Length > 4) return false;
            for (int i = 0; i < g[0].Length; i++)
                if (g[0][i] < 'A' || g[0][i] > 'Z') return false;
            for (int i = 1; i < 5; i++)
            {
                if (g[i].Length != 4) return false;
                for (int j = 0; j < 4; j++)
                {
                    char c = g[i][j];
                    if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) return false;
                }
            }
            return true;
        }

        public static string MaskKey(string key)
        {
            string k = NormalizeKey(key);
            if (k.Length < 4) return "••••";
            return "••••-••••-••••-" + k.Substring(k.Length - 4);
        }

        private static string Sha256Hex(string value)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] b = sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? ""));
                var sb = new StringBuilder(64);
                foreach (byte x in b)
                    sb.Append(x.ToString("x2"));
                return sb.ToString();
            }
        }

        // ------------------------------------------------------------
        // Registry fetch + verify
        // ------------------------------------------------------------

        private sealed class RegistryFetch
        {
            public bool Ok;
            public string Text = "";
            public long ServerUnix;
            public string Error = "";
        }

        private static async Task<RegistryFetch> FetchRegistryAsync(bool fresh)
        {
            var r = new RegistryFetch();
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, fresh
                    ? "https://api.github.com/repos/" + GITHUB_OWNER + "/" + LICENSE_REPO +
                      "/contents/" + REGISTRY_PATH + "?ref=" + BRANCH
                    : "https://raw.githubusercontent.com/" + GITHUB_OWNER + "/" + LICENSE_REPO +
                      "/" + BRANCH + "/" + REGISTRY_PATH + "?cb=" + DateTime.UtcNow.Ticks))
                {
                    if (fresh)
                        req.Headers.Accept.ParseAdd("application/vnd.github.raw");

                    using (HttpResponseMessage resp = await Http.SendAsync(req))
                    {
                        r.ServerUnix = resp.Headers.Date != null
                            ? resp.Headers.Date.Value.ToUnixTimeSeconds()
                            : 0;
                        if (resp.StatusCode != System.Net.HttpStatusCode.OK)
                        {
                            r.Error = "HTTP " + (int)resp.StatusCode;
                            return r;
                        }
                        r.Text = await resp.Content.ReadAsStringAsync();
                        r.Ok = true;
                    }
                }
            }
            catch (Exception ex)
            {
                r.Error = "Нет подключения к сети.";
            }
            return r;
        }

        private static bool VerifySignature(string text, out string payload, out string error)
        {
            payload = "";
            error = "";
            const string marker = "\n#SIG|";
            string t = (text ?? "").Replace("\r", "");
            int idx = t.LastIndexOf(marker, StringComparison.Ordinal);
            if (idx < 0)
            {
                error = "Данные лицензий повреждены.";
                return false;
            }

            payload = t.Substring(0, idx);
            try
            {
                byte[] sig = Convert.FromBase64String(t.Substring(idx + marker.Length).Trim());
                RSAParameters p = new RSAParameters
                {
                    Modulus = Convert.FromBase64String(RegPublicModulus),
                    Exponent = Convert.FromBase64String(RegPublicExponent)
                };
                using (RSA rsa = RSA.Create())
                {
                    rsa.ImportParameters(p);
                    if (!rsa.VerifyData(Encoding.UTF8.GetBytes(payload), sig,
                            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                    {
                        error = "Данные лицензий не прошли проверку.";
                        return false;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                error = "Проверка подписи не удалась.";
                return false;
            }
        }

        private sealed class Rec
        {
            public string Mode = "";
            public long Duration, Fixed;
            public bool Revoked;
        }

        private static bool TryReadRegistry(string text, out long seq, out Rec rec, out string error)
        {
            seq = 0;
            rec = null;
            error = "";

            if (!VerifySignature(text, out string payload, out error))
                return false;

            string[] lines = payload.Split('\n');
            string[] head = lines[0].Split('|');
            if (head.Length < 3 || head[0] != "IWREG" || head[1] != "2" ||
                !long.TryParse(head[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out seq))
            {
                error = "Unsupported registry version.";
                return false;
            }

            return true;
        }

        private static Rec FindRecord(string text, string id)
        {
            string payload = text.Replace("\r", "");
            int idx = payload.LastIndexOf("\n#SIG|", StringComparison.Ordinal);
            if (idx >= 0)
                payload = payload.Substring(0, idx);

            string[] lines = payload.Split('\n');
            for (int i = 1; i < lines.Length; i++)
            {
                string[] f = lines[i].Split('|');
                if (f.Length < 8 || f[0] != "R" || f[1].Length != 64)
                    continue;
                if (!string.Equals(f[1], id, StringComparison.OrdinalIgnoreCase))
                    continue;

                var r = new Rec { Mode = f[2] };
                long.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out r.Duration);
                long.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out r.Fixed);
                r.Revoked = f[5].IndexOf('R') >= 0;
                if (r.Duration < 0 || r.Duration > 4102444800L ||
                    r.Fixed < 0 || r.Fixed > 4102444800L)
                    continue;
                return r;
            }
            return null;
        }

        // Full check: fresh API copy first, raw CDN fallback, signature verified
        // both ways. Returns Exists=false + Error on network/registry problems.
        public static async Task<LicenseCheck> CheckKeyAsync(string rawKey, Action<string> log)
        {
            var result = new LicenseCheck();
            string key = NormalizeKey(rawKey);
            string id = Sha256Hex("IWK1|" + key);
            string lastError = "База лицензий недоступна.";

            int[] passes = { 1, 0 }; // 1 = fresh API, 0 = raw CDN
            for (int pi = 0; pi < passes.Length; pi++)
            {
                bool fresh = passes[pi] == 1;
                if (fresh)
                    log("Проверка лицензии…");
                RegistryFetch reg = await FetchRegistryAsync(fresh);

                if (!reg.Ok)
                {
                    lastError = reg.Error;
                    continue;
                }
                if (reg.ServerUnix > 0)
                    result.ServerUnix = reg.ServerUnix;

                if (!TryReadRegistry(reg.Text, out long seq, out _, out string err))
                {
                    log("Проверка не удалась: " + err);
                    lastError = err;
                    continue;
                }

                Rec r = FindRecord(reg.Text, id);
                if (r == null)
                {
                    result.Error = "";
                    result.Exists = false;
                    return result;
                }

                result.Exists = true;
                result.Revoked = r.Revoked;
                result.Mode = r.Mode;
                result.DurationDays = r.Duration / 86400;
                result.FixedUnix = r.Fixed;
                return result;
            }

            result.Error = lastError;
            return result;
        }

        // ------------------------------------------------------------
        // HANDOFF FILE (the loader -> game key transfer)
        // ------------------------------------------------------------

        public static string HandoffPath(string gameRoot)
        {
            return Path.Combine(gameRoot, HandoffFile);
        }

        public static void WriteHandoff(string gameRoot, string rawKey)
        {
            string key = NormalizeKey(rawKey);
            if (!IsValidFormat(key))
                throw new InvalidOperationException("Invalid key format.");

            string content =
                "IWH1\n" +
                Convert.ToBase64String(Encoding.UTF8.GetBytes(key)) + "\n" +
                Sha256Hex("IWH1|" + key).Substring(0, 16) + "\n";
            File.WriteAllText(HandoffPath(gameRoot), content);
        }

        public static string ReadHandoff(string gameRoot)
        {
            try
            {
                string p = HandoffPath(gameRoot);
                if (!File.Exists(p))
                    return "";
                string[] lines = File.ReadAllLines(p);
                if (lines.Length < 3 || lines[0] != "IWH1")
                    return "";
                string key = NormalizeKey(Encoding.UTF8.GetString(Convert.FromBase64String(lines[1].Trim())));
                if (!IsValidFormat(key))
                    return "";
                if (!string.Equals(Sha256Hex("IWH1|" + key).Substring(0, 16),
                        lines[2].Trim(), StringComparison.OrdinalIgnoreCase))
                    return "";
                return key;
            }
            catch
            {
                return "";
            }
        }

        public static bool DeleteHandoff(string gameRoot)
        {
            try
            {
                string p = HandoffPath(gameRoot);
                if (File.Exists(p))
                {
                    File.Delete(p);
                    return true;
                }
            }
            catch
            {
                // Nothing to do.
            }
            return false;
        }
    }
}
