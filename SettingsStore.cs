using System;
using System.IO;
using System.Text.Json;

namespace InsightwareLoader
{
    // Small JSON settings stored in %APPDATA%\InsightwareLoader.
    public static class SettingsStore
    {
        public sealed class Data
        {
            public int Scheme { get; set; }
            public string GamePath { get; set; } = "";
        }

        private static string DirPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "InsightwareLoader"); }
        }

        private static string FilePath
        {
            get { return Path.Combine(DirPath, "settings.json"); }
        }

        public static Data Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath)) ?? new Data();
            }
            catch
            {
                // Broken settings fall back to defaults.
            }
            return new Data();
        }

        public static void Save(Data data)
        {
            try
            {
                Directory.CreateDirectory(DirPath);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch
            {
                // Settings are a convenience, not a requirement.
            }
        }
    }
}
