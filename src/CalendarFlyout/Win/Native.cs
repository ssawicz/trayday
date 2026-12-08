using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CalendarFlyout.Core;
using Microsoft.Win32;

// Biblioteki systemowe (user32, kernel32, crypt32) tylko z System32, nie z katalogu programu (SEC-25).
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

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

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        private const uint GW_OWNER = 4;

        /// <summary>
        /// Okno na pierwszym planie to jedno z <paramref name="roots"/> albo okno przez nie posiadane
        /// (np. MessageBox panelu szczegółów). Po to, żeby panel kalendarza nie znikał, gdy fokus przechodzi do panelu obok.
        /// </summary>
        public static bool ForegroundIsWithin(params IntPtr[] roots)
        {
            var h = GetForegroundWindow();
            for (int depth = 0; h != IntPtr.Zero && depth < 8; depth++)
            {
                if (Array.IndexOf(roots, h) >= 0) return true;
                h = GetWindow(h, GW_OWNER);
            }
            return false;
        }
    }

    /// <summary>
    /// DPAPI (CryptProtectData) przez P/Invoke – szyfrowanie kluczem konta Windows bieżącego użytkownika.
    /// Inny użytkownik ani inny komputer nie odczyta zaszyfrowanych danych. To nie chroni przed złośliwym
    /// programem działającym na tym samym koncie: odszyfruje dane tak samo jak TrayDay (entropia jest stała
    /// i jawna; jej zmiana nic by nie dała, SEC-31).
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

        // Pośrednie tablice z jawnym tekstem są zerowane (stringi .NET nie dają się wyczyścić) (SEC-31).
        public static string ProtectString(string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s);
            try { return Convert.ToBase64String(Protect(bytes)); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }

        public static string? TryUnprotectString(string? b64)
        {
            if (string.IsNullOrEmpty(b64)) return null;
            byte[]? plain = null;
            try
            {
                plain = Unprotect(Convert.FromBase64String(b64));
                return Encoding.UTF8.GetString(plain);
            }
            catch { return null; }
            finally { if (plain != null) CryptographicOperations.ZeroMemory(plain); }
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
        /// <summary>
        /// Nazwa pliku bez jawnych identyfikatorów (np. adresu e-mail kalendarza Google): prefiks źródła
        /// („g_” Google, „m_” Microsoft, „x_” iCal) i skrót SHA-256 klucza.
        /// </summary>
        internal static string FileNameFor(string key)
        {
            var prefix = key.Length > 1 && key[1] == ':' && char.IsAsciiLetterLower(key[0]) ? key[..1] + "_" : "x_";
            var h = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)), 0, 16);
            return prefix + h + ".bin";
        }

        private static string PathFor(string key) => Path.Combine(AppPaths.Cache, FileNameFor(key));

        private static readonly Regex CurrentName = new(@"^[a-z]_[0-9A-F]{32}\.bin$", RegexOptions.CultureInvariant);

        /// <summary>Usuwa pliki ze starymi nazwami (jawny klucz); pamięć podręczna odbuduje się przy odświeżeniu.</summary>
        public static void RemoveLegacyFiles()
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(AppPaths.Cache, "*.bin"))
                    if (!CurrentName.IsMatch(Path.GetFileName(f)))
                        try { File.Delete(f); } catch { }
            }
            catch (Exception ex) { ErrorLog.Write(ex); }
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

        /// <summary>Usuwa wszystkie pliki jednego źródła (np. 'm' = Microsoft), także kalendarzy spoza bieżącej listy.</summary>
        public void DeleteSource(char prefix)
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(AppPaths.Cache, prefix + "_*.bin"))
                    try { File.Delete(f); } catch { }
            }
            catch (Exception ex) { ErrorLog.Write(ex); }
        }
    }

    /// <summary>
    /// Preferencje w %APPDATA%\CalendarFlyout\settings.json (profil Roaming, bez sekretów), a sekrety
    /// (zaszyfrowane DPAPI tokeny, dane klienta OAuth, adresy iCal) w %LOCALAPPDATA%\CalendarFlyout\secrets.json.
    /// </summary>
    internal sealed class SettingsStore
    {
        private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };
        /// <summary>Większy plik ustawień jest traktowany jak uszkodzony (normalnie ma kilka KB).</summary>
        private const long MaxFileBytes = 8 * 1024 * 1024;
        private string FilePath => Path.Combine(AppPaths.Roaming, "settings.json");
        private string BackupPath => FilePath + ".bak";
        private string SecretsPath => Path.Combine(AppPaths.Local, "secrets.json");

        /// <summary>
        /// Odczyt pliku ustawień i kopii .bak się nie udał. Automatyczne zapisy są wtedy pomijane,
        /// żeby puste ustawienia nie nadpisały pliku; dopiero zmiana zrobiona przez użytkownika go zastępuje.
        /// </summary>
        public bool LoadFailed { get; private set; }
        /// <summary>Ustawienia wczytano z kopii .bak, bo settings.json był uszkodzony.</summary>
        public bool RestoredFromBackup { get; private set; }
        /// <summary>Kopia uszkodzonego pliku (settings.json.broken-data), gdy powstała.</summary>
        public string? BrokenCopyPath { get; private set; }

        public AppSettings Load()
        {
            var s = LoadPreferences(out var raw);
            var secrets = LoadSecrets();
            // wersje do 1.3.0 trzymały sekrety w settings.json (Roaming): przenosimy je do secrets.json
            var legacy = raw != null ? SettingsSecrets.ReadLegacy(raw) : new LocalSecrets();
            SettingsSecrets.Apply(s, secrets, legacy);
            SafeColor.NormalizeAll(s); // kolory z pliku przed jakimkolwiek renderem (SEC-36)
            if (!legacy.IsEmpty && !LoadFailed)
            {
                try
                {
                    Save(s);        // najpierw secrets.json, potem settings.json bez pól Protected*
                    PurgeBackups(); // kopie .bak/.broken w Roaming mają jeszcze stare sekrety
                }
                catch (Exception ex) { ErrorLog.Write(ex); }
            }
            return s;
        }

        private AppSettings LoadPreferences(out string? raw)
        {
            raw = null;
            if (!File.Exists(FilePath)) return new AppSettings();
            if (TryRead(FilePath, out AppSettings? s, out raw)) return s!;

            // uszkodzony plik: kopia bez nadpisywania poprzednich, potem próba kopii zapasowej
            try
            {
                var broken = $"{FilePath}.broken-{DateTime.Now:yyyyMMddHHmmss}";
                if (!File.Exists(broken)) File.Copy(FilePath, broken);
                BrokenCopyPath = broken;
            }
            catch (Exception ex) { ErrorLog.Write(ex); }

            if (File.Exists(BackupPath) && TryRead(BackupPath, out AppSettings? bak, out raw))
            {
                RestoredFromBackup = true;
                return bak!;
            }
            raw = null;
            LoadFailed = true;
            return new AppSettings();
        }

        private LocalSecrets LoadSecrets()
        {
            if (File.Exists(SecretsPath) && TryRead(SecretsPath, out LocalSecrets? s, out _)) return s!;
            if (File.Exists(SecretsPath + ".bak") && TryRead(SecretsPath + ".bak", out LocalSecrets? bak, out _)) return bak!;
            return new LocalSecrets();
        }

        private static bool TryRead<T>(string path, out T? value, out string? raw) where T : class
        {
            value = null;
            raw = null;
            try
            {
                if (new FileInfo(path).Length > MaxFileBytes) throw new InvalidDataException("plik ustawień jest za duży");
                raw = File.ReadAllText(path);
                value = JsonSerializer.Deserialize<T>(raw, Opts) ?? throw new InvalidDataException("pusty plik ustawień");
                return true;
            }
            catch (Exception ex)
            {
                ErrorLog.Write(ex);
                raw = null;
                return false;
            }
        }

        // Zapis rotowanego tokenu Microsoft idzie przez wątek UI (MicrosoftHub), blokada to obrona w głąb.
        private static readonly object SaveLock = new();

        /// <summary>Zapis po zmianie zrobionej przez użytkownika: zastępuje też plik, którego nie dało się wczytać.</summary>
        public void Save(AppSettings s) => Save(s, force: true);

        /// <summary>Zapis automatyczny (przypomnienia, nowy token): pomijany, gdy odczyt ustawień się nie udał.</summary>
        public void SaveIfLoaded(AppSettings s) => Save(s, force: false);

        private void Save(AppSettings s, bool force)
        {
            lock (SaveLock)
            {
                if (LoadFailed && !force) return;
                // sekrety najpierw: przerwany zapis nigdy nie gubi tokenów (stary settings.json je jeszcze ma)
                WriteDurable(SecretsPath, SettingsSecrets.Extract(s));
                WriteDurable(FilePath, s);
                LoadFailed = false;
            }
        }

        /// <summary>Trwały zapis: po zaniku zasilania plik jest stary albo nowy, nigdy pusty.</summary>
        private static void WriteDurable<T>(string path, T value)
        {
            var tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(fs, value, Opts);
                fs.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
            else File.Move(tmp, path);
        }

        /// <summary>
        /// Usuwa kopie ustawień i sekretów (.bak, .tmp, .broken*), w których mogą zostać zaszyfrowane tokeny
        /// i adresy. Wołane po „Rozłącz”, po usunięciu kalendarza i po migracji, po udanym zapisie.
        /// </summary>
        public void PurgeBackups()
        {
            lock (SaveLock)
            {
                var targets = new[]
                {
                    (AppPaths.Roaming, "settings.json.bak"), (AppPaths.Roaming, "settings.json.tmp"), (AppPaths.Roaming, "settings.json.broken*"),
                    (AppPaths.Local, "secrets.json.bak"), (AppPaths.Local, "secrets.json.tmp"),
                };
                foreach (var (dir, pattern) in targets)
                    foreach (var f in Directory.EnumerateFiles(dir, pattern))
                        try { File.Delete(f); } catch (Exception ex) { ErrorLog.Write(ex); }
                BrokenCopyPath = null;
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
                var sb = new StringBuilder();
                sb.Append($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {ex.GetType().FullName}: {ex.Message}{Environment.NewLine}{ex.StackTrace}{Environment.NewLine}");
                // przyczyny: tylko typ i komunikat (SEC-26)
                int depth = 0;
                for (var inner = ex.InnerException; inner != null && depth < 5; inner = inner.InnerException, depth++)
                    sb.Append($"  <- {inner.GetType().FullName}: {inner.Message}{Environment.NewLine}");
                sb.Append(Environment.NewLine);
                File.AppendAllText(p, sb.ToString());
            }
            catch { }
        }
    }
}
