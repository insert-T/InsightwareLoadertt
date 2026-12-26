using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace InsightwareLoader
{
    // Machine-bound encrypted storage for the activated license key.
    // Uses Windows DPAPI in CurrentUser scope: only this Windows account
    // on this machine can decrypt the stored value.
    public static class KeyVault
    {
        private const string FileName = "license.key";
        private const string EntropySeed = "InsightwareLoader|LicenseKey|v1";
        private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;

        private static string DirPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "InsightwareLoader");

        private static string FilePath => Path.Combine(DirPath, FileName);

        [StructLayout(LayoutKind.Sequential)]
        private struct DATA_BLOB
        {
            public IntPtr cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(
            ref DATA_BLOB dataIn,
            string description,
            ref DATA_BLOB entropy,
            IntPtr reserved,
            IntPtr prompt,
            uint flags,
            out DATA_BLOB dataOut);

        [DllImport("crypt32.dll", SetLastError = true)]
        private static extern bool CryptUnprotectData(
            ref DATA_BLOB dataIn,
            IntPtr description,
            ref DATA_BLOB entropy,
            IntPtr reserved,
            IntPtr prompt,
            uint flags,
            out DATA_BLOB dataOut);

        private static DATA_BLOB AllocBlob(byte[] data)
        {
            IntPtr ptr = Marshal.AllocHGlobal(data.Length);
            Marshal.Copy(data, 0, ptr, data.Length);
            return new DATA_BLOB { cbData = (IntPtr)data.Length, pbData = ptr };
        }

        private static byte[] ReadAndFree(ref DATA_BLOB blob)
        {
            var bytes = new byte[blob.cbData.ToInt64()];
            Marshal.Copy(blob.pbData, bytes, 0, bytes.Length);
            Marshal.FreeHGlobal(blob.pbData);
            blob.pbData = IntPtr.Zero;
            return bytes;
        }

        public static void Store(string key)
        {
            byte[] plain = Encoding.UTF8.GetBytes(key);
            DATA_BLOB input = AllocBlob(plain);
            DATA_BLOB entropy = AllocBlob(Encoding.UTF8.GetBytes(EntropySeed));
            try
            {
                if (!CryptProtectData(ref input, "Insightware license key", ref entropy,
                        IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out DATA_BLOB encrypted))
                    throw new InvalidOperationException(
                        "DPAPI protect failed (error " + Marshal.GetLastWin32Error() + ")");

                Directory.CreateDirectory(DirPath);
                File.WriteAllText(FilePath, Convert.ToBase64String(ReadAndFree(ref encrypted)));
            }
            finally
            {
                Marshal.FreeHGlobal(input.pbData);
                Marshal.FreeHGlobal(entropy.pbData);
            }
        }

        public static string? Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                    return null;

                byte[] encoded = Convert.FromBase64String(File.ReadAllText(FilePath));
                DATA_BLOB input = AllocBlob(encoded);
                DATA_BLOB entropy = AllocBlob(Encoding.UTF8.GetBytes(EntropySeed));
                try
                {
                    if (!CryptUnprotectData(ref input, IntPtr.Zero, ref entropy,
                            IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out DATA_BLOB decrypted))
                        return null;

                    return Encoding.UTF8.GetString(ReadAndFree(ref decrypted));
                }
                finally
                {
                    Marshal.FreeHGlobal(input.pbData);
                    Marshal.FreeHGlobal(entropy.pbData);
                }
            }
            catch
            {
                // A broken or foreign vault entry simply reads as "no key".
                return null;
            }
        }

        public static void Clear()
        {
            try
            {
                if (File.Exists(FilePath))
                    File.Delete(FilePath);
            }
            catch
            {
                // Storage cleanup is best effort.
            }
        }
    }
}
