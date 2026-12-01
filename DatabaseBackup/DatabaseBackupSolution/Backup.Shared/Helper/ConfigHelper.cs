using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Backup.Shared.Helper
{
    public static class ConfigHelper
    {
        public static string ResolveExternalConfigPath(string fileName = "backup-config.json", int maxLevelsUp = 6)
        {
            var currentDir = new DirectoryInfo(AppContext.BaseDirectory);

            for (int i = 0; i <= maxLevelsUp && currentDir != null; i++)
            {
                var candidate = Path.Combine(currentDir.FullName, "BackupConfig", fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                currentDir = currentDir.Parent;
            }

            return Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "BackupConfig", fileName);
        }
    }
}
