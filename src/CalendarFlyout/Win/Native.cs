using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using CalendarFlyout.Core;
using Microsoft.Win32;

namespace CalendarFlyout.Win
{
    internal static class NativeMethods
    {
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;
        public const int WM_HOTKEY = 0x0312;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);
    }

    /// <summary>
    /// DPAPI (CryptProtectData) przez P/Invoke – szyfrowanie kluczem konta Windows bieżącego użytkownika.
    /// Inny użytkownik ani inny komputer nie odczyta zaszyfrowanych danych.
    /// </summary>
    internal static class Dpapi
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CalendarFlyout.v1/ssawicz");
        private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        private struct DATA_BLOB
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref DATA_BLOB pDataIn, string? szDataDescr, ref DATA_BLOB pOptionalEntropy,
            IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref DATA_BLOB pDataIn, IntPtr ppszDataDescr, ref DATA_BLOB pOptionalEntropy,
            IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        public static byte[] Protect(byte[] data) => Run(data, protect: true);
        public static byte[] Unprotect(byte[] data) => Run(data, protect: false);

        public static string ProtectString(string s) => Convert.ToBase64String(Protect(Encoding.UTF8.GetBytes(s)));

        public static string? TryUnprotectString(string? b64)
        {
            if (string.IsNullOrEmpty(b64)) return null;
            try { return Encoding.UTF8.GetString(Unprotect(Convert.FromBase64String(b64))); }
            catch { return null; }
        }

        private static byte[] Run(byte[] data, bool protect)
        {
            var inBlob = ToBlob(data);
            var entBlob = ToBlob(Entropy);
            var outBlob = new DATA_BLOB();
            try
            {
                bool ok = protect
                    ? CryptProtectData(ref inBlob, "CalendarFlyout", ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref outBlob)
                    : CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref outBlob);
                if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                var result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
                return result;
            }
            finally
            {
                FreeBlob(ref inBlob);
                FreeBlob(ref entBlob);
                if (outBlob.pbData != IntPtr.Zero)
                {
                    ZeroMemory(outBlob.pbData, outBlob.cbData);
                    LocalFree(outBlob.pbData);
                }
            }
        }

        private static DATA_BLOB ToBlob(byte[] data)
        {
            var p = Marshal.AllocHGlobal(Math.Max(1, data.Length));
            Marshal.Copy(data, 0, p, data.Length);
            return new DATA_BLOB { cbData = data.Length, pbData = p };
        }

        private static void FreeBlob(ref DATA_BLOB b)
        {
            if (b.pbData == IntPtr.Zero) return;
            ZeroMemory(b.pbData, b.cbData);
            Marshal.FreeHGlobal(b.pbData);
            b.pbData = IntPtr.Zero;
        }

        private static void ZeroMemory(IntPtr p, int len)
        {
            for (int i = 0; i < len; i++) Marshal.WriteByte(p, i, 0);
        }
    }

    internal static class AppPaths
    {
        public static string Roaming => Ensure(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CalendarFlyout"));
        public static string Local => Ensure(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CalendarFlyout"));
        public static string Cache => Ensure(Path.Combine(Local, "cache"));

        private static string Ensure(string p) { Directory.CreateDirectory(p); return p; }
    }

    /// <summary>Cache plików .ics zaszyfrowany DPAPI (%LOCALAPPDATA%\CalendarFlyout\cache).</summary>
    internal sealed class DpapiFileCache : ITextCache
    {
        private static string PathFor(string key)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) key = key.Replace(c, '_');
            return Path.Combine(AppPaths.Cache, key + ".bin");
        }

        public string? Read(string key)
        {
            var p = PathFor(key);
            if (!File.Exists(p)) return null;
            try { return Encoding.UTF8.GetString(Dpapi.Unprotect(File.ReadAllBytes(p))); }
            catch { return null; }
        }

        public void Write(string key, string text)
        {
            var p = PathFor(key);
            var tmp = p + ".tmp";
            File.WriteAllBytes(tmp, Dpapi.Protect(Encoding.UTF8.GetBytes(text)));
            File.Move(tmp, p, overwrite: true);
        }

        public void Delete(string key)
        {
            try { File.Delete(PathFor(key)); } catch { }
        }
    }

    /// <summary>Ustawienia w %APPDATA%\CalendarFlyout\settings.json (adresy iCal tylko zaszyfrowane).</summary>
    internal sealed class SettingsStore
    {
        private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };
        private string FilePath => Path.Combine(AppPaths.Roaming, "settings.json");

        public AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Opts) ?? new AppSettings();
            }
            catch (Exception ex)
            {
                ErrorLog.Write(ex);
                try { File.Copy(FilePath, FilePath + ".broken", overwrite: true); } catch { }
            }
            return new AppSettings();
        }

        // Zapis bywa wołany także z wątku w tle (nowy refresh token Microsoft), więc jeden zapis naraz.
        private static readonly object SaveLock = new();

        public void Save(AppSettings s)
        {
            lock (SaveLock)
            {
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(s, Opts), Encoding.UTF8);
                File.Move(tmp, FilePath, overwrite: true);
            }
        }
    }

    internal static class AutoStart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "CalendarFlyout";

        private static string Command => $"\"{Environment.ProcessPath}\"";

        public static bool IsEnabled()
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) is string v && string.Equals(v, Command, StringComparison.OrdinalIgnoreCase);
        }

        public static void Set(bool enabled)
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled) k.SetValue(ValueName, Command);
            else k.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>Log błędów w %LOCALAPPDATA%\CalendarFlyout\error.log. Nie zapisujemy tu adresów iCal.</summary>
    internal static class ErrorLog
    {
        public static void Write(Exception ex)
        {
            try
            {
                var p = Path.Combine(AppPaths.Local, "error.log");
                if (File.Exists(p) && new FileInfo(p).Length > 1_000_000) File.Delete(p);
                File.AppendAllText(p, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {ex.GetType().FullName}: {ex.Message}{Environment.NewLine}{ex.StackTrace}{Environment.NewLine}{Environment.NewLine}");
            }
            catch { }
        }
    }
}
