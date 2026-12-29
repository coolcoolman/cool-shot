using System;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SnapShot
{
    internal class AppConfig
    {
        public uint Modifiers;
        public Keys Key;
        public bool AutoStart;
        public string Language;
        public bool RecordSystemAudio;
        public bool RecordMicAudio;

        public AppConfig()
        {
            Modifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
            Key = Keys.A;
            AutoStart = false;
            Language = "zh";
            RecordSystemAudio = true;
            RecordMicAudio = false;
        }

        public string GetHotkeyDisplayText()
        {
            string s = "";
            if ((Modifiers & NativeMethods.MOD_CONTROL) != 0) s += "Ctrl + ";
            if ((Modifiers & NativeMethods.MOD_ALT) != 0) s += "Alt + ";
            if ((Modifiers & NativeMethods.MOD_SHIFT) != 0) s += "Shift + ";
            if ((Modifiers & NativeMethods.MOD_WIN) != 0) s += "Win + ";
            s += FormatKeyName(Key);
            return s;
        }

        private static string FormatKeyName(Keys k)
        {
            if (k >= Keys.D0 && k <= Keys.D9) return ((int)(k - Keys.D0)).ToString();
            if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return "Num" + ((int)(k - Keys.NumPad0)).ToString();
            return k.ToString();
        }
    }

    internal static class ConfigManager
    {
        private const string RunRegPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRunName = "SnapShotTool";

        private static string GetConfigPath()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnapShot");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return Path.Combine(dir, "config.ini");
        }

        public static AppConfig Load()
        {
            AppConfig cfg = new AppConfig();
            try
            {
                string path = GetConfigPath();
                if (File.Exists(path))
                {
                    string[] lines = File.ReadAllLines(path);
                    foreach (string line in lines)
                    {
                        int idx = line.IndexOf('=');
                        if (idx <= 0) continue;
                        string k = line.Substring(0, idx).Trim();
                        string v = line.Substring(idx + 1).Trim();
                        if (k == "Modifiers")
                        {
                            uint m;
                            if (uint.TryParse(v, out m)) cfg.Modifiers = m;
                        }
                        else if (k == "Key")
                        {
                            int ki;
                            if (int.TryParse(v, out ki)) cfg.Key = (Keys)ki;
                        }
                        else if (k == "Language")
                        {
                            cfg.Language = (v.ToLowerInvariant().StartsWith("en")) ? "en" : "zh";
                        }
                        else if (k == "RecordSystemAudio")
                        {
                            cfg.RecordSystemAudio = (v == "1" || v.ToLowerInvariant() == "true");
                        }
                        else if (k == "RecordMicAudio")
                        {
                            cfg.RecordMicAudio = (v == "1" || v.ToLowerInvariant() == "true");
                        }
                    }
                }
            }
            catch
            {
            }
            cfg.AutoStart = IsAutoStartEnabled();
            return cfg;
        }

        public static void Save(AppConfig cfg)
        {
            try
            {
                string path = GetConfigPath();
                string content = "Modifiers=" + cfg.Modifiers.ToString() +
                                 "\r\nKey=" + ((int)cfg.Key).ToString() +
                                 "\r\nLanguage=" + (string.IsNullOrEmpty(cfg.Language) ? "zh" : cfg.Language) +
                                 "\r\nRecordSystemAudio=" + (cfg.RecordSystemAudio ? "1" : "0") +
                                 "\r\nRecordMicAudio=" + (cfg.RecordMicAudio ? "1" : "0") +
                                 "\r\n";
                File.WriteAllText(path, content);
            }
            catch
            {
            }
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppRunName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetAutoStart(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegPath, true))
                {
                    if (key == null) return;
                    if (enabled)
                    {
                        key.SetValue(AppRunName, "\"" + Application.ExecutablePath + "\"");
                    }
                    else
                    {
                        key.DeleteValue(AppRunName, false);
                    }
                }
            }
            catch
            {
            }
        }
    }
}
