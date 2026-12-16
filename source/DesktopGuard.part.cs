    // 桌面路径拦截：位于系统桌面目录或路径含 Desktop/桌面 目录段即禁止启动
    static class DesktopGuard
    {
        private static readonly string[] DesktopSegments = { "desktop", "桌面" };

        public static bool IsBlockedPath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return false;
                string full = Path.GetFullPath(path);
                string[] parts = full.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string seg in parts)
                {
                    string s = seg.Trim().TrimEnd('.', ' ');
                    foreach (string bad in DesktopSegments)
                    {
                        if (string.Equals(s, bad, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
                return false;
            }
            catch { return false; }
        }

        public static bool IsBlocked()
        {
            try
            {
                string baseDir = Paths.BaseDir;
                if (IsBlockedPath(baseDir)) return true;
                string userDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (IsUnder(baseDir, userDesktop)) return true;
                string publicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                if (IsUnder(baseDir, publicDesktop)) return true;
                return false;
            }
            catch { return false; }
        }

        private static bool IsUnder(string path, string root)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(root)) return false;
                string p = Path.GetFullPath(path).TrimEnd('\\', '/');
                string r = Path.GetFullPath(root).TrimEnd('\\', '/');
                if (p.Length == 0 || r.Length == 0) return false;
                if (string.Equals(p, r, StringComparison.OrdinalIgnoreCase)) return true;
                return p.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }

