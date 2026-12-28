using System;

namespace SnapShot
{
    internal static class Lang
    {
        private static string _current = "zh";

        public static string Current
        {
            get { return _current; }
        }

        public static bool IsEn
        {
            get { return _current == "en"; }
        }

        public static void Set(string code)
        {
            if (!string.IsNullOrEmpty(code) && code.Trim().ToLowerInvariant().StartsWith("en"))
            {
                _current = "en";
            }
            else
            {
                _current = "zh";
            }
        }

        public static string T(string zh, string en)
        {
            return (_current == "en") ? en : zh;
        }
    }
}
