    // ------------------------------------------------------------------
    // 桌面路径拦截：程序任何部分都禁止在桌面目录（含其子目录）启动
    //   规则一：程序所在目录等于或位于系统认定的桌面目录（当前用户桌面 / 公共桌面）之下
    //   规则二：严格按目录名，路径任意一级为 Desktop 或 桌面 即禁止
    // ------------------------------------------------------------------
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

