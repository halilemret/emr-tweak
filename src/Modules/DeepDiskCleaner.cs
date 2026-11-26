using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace EmrTweak.Modules
{
    public sealed class CleanupCategory
    {
        public string Id { get; set; }
        public string NameTr { get; set; }
        public string NameEn { get; set; }
        public long BytesFound { get; set; }
        public int FileCount { get; set; }

        public CleanupCategory()
        {
            Id = string.Empty;
            NameTr = string.Empty;
            NameEn = string.Empty;
            BytesFound = 0;
            FileCount = 0;
        }
    }

    public static class DeepDiskCleaner
    {
        private sealed class CategoryDef
        {
            public string Id;
            public string NameTr;
            public string NameEn;
            public string[] Paths;

            public CategoryDef(string id, string nameTr, string nameEn, string[] paths)
            {
                Id = id;
                NameTr = nameTr;
                NameEn = nameEn;
                Paths = paths;
            }
        }

        private static List<CategoryDef> GetCategoryDefinitions()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (string.IsNullOrEmpty(winDir))
            {
                winDir = @"C:\Windows";
            }

            List<CategoryDef> defs = new List<CategoryDef>();

            defs.Add(new CategoryDef(
                "user_temp",
                "Kullanıcı Geçici Dosyaları",
                "User Temporary Files",
                new string[] { Path.GetTempPath() }));

            defs.Add(new CategoryDef(
                "win_temp",
                "Windows Geçici Dosyaları",
                "Windows Temporary Files",
                new string[] { Path.Combine(winDir, "Temp") }));

            defs.Add(new CategoryDef(
                "prefetch",
                "Windows Prefetch Önbelleği",
                "Windows Prefetch Cache",
                new string[] { Path.Combine(winDir, "Prefetch") }));

            defs.Add(new CategoryDef(
                "wu_cache",
                "Windows Update Önbelleği",
                "Windows Update Cache",
                new string[] { Path.Combine(winDir, @"SoftwareDistribution\Download") }));

            List<string> shaderPaths = new List<string>();
            if (!string.IsNullOrEmpty(localAppData))
            {
                shaderPaths.Add(Path.Combine(localAppData, "D3DSCache"));
                shaderPaths.Add(Path.Combine(localAppData, @"NVIDIA\DXCache"));
                shaderPaths.Add(Path.Combine(localAppData, @"NVIDIA\GLCache"));
                shaderPaths.Add(Path.Combine(localAppData, @"AMD\DxCache"));
                shaderPaths.Add(Path.Combine(localAppData, @"AMD\GLCache"));
                shaderPaths.Add(Path.Combine(localAppData, @"AMD\DxcCache"));
            }

            defs.Add(new CategoryDef(
                "shader_cache",
                "DirectX / NVIDIA / AMD Shader Önbelleği",
                "DirectX / NVIDIA / AMD Shader Cache",
                shaderPaths.ToArray()));

            List<string> crashPaths = new List<string>();
            if (!string.IsNullOrEmpty(localAppData))
            {
                crashPaths.Add(Path.Combine(localAppData, "CrashDumps"));
            }
            crashPaths.Add(Path.Combine(winDir, "Minidump"));

            defs.Add(new CategoryDef(
                "crash_dumps",
                "Çökme Dökümleri (Crash Dumps)",
                "Crash Dumps",
                crashPaths.ToArray()));

            defs.Add(new CategoryDef(
                "delivery_opt",
                "Teslim İyileştirme Önbelleği",
                "Delivery Optimization Cache",
                new string[] { Path.Combine(winDir, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache") }));

            return defs;
        }

        public static List<CleanupCategory> ScanReclaimableSpace()
        {
            List<CategoryDef> defs = GetCategoryDefinitions();
            List<CleanupCategory> results = new List<CleanupCategory>();

            for (int i = 0; i < defs.Count; i++)
            {
                CategoryDef def = defs[i];
                long totalBytes = 0;
                int totalFiles = 0;

                for (int p = 0; p < def.Paths.Length; p++)
                {
                    ScanDirectorySafe(def.Paths[p], ref totalBytes, ref totalFiles);
                }

                CleanupCategory cat = new CleanupCategory();
                cat.Id = def.Id;
                cat.NameTr = def.NameTr;
                cat.NameEn = def.NameEn;
                cat.BytesFound = totalBytes;
                cat.FileCount = totalFiles;
                results.Add(cat);
            }

            return results;
        }

        public static long CleanCategories(List<string> categoryIds, out int deletedFiles, out string summaryTr, out string summaryEn)
        {
            deletedFiles = 0;
            long freedBytes = 0;
            int skippedFiles = 0;

            if (categoryIds == null || categoryIds.Count == 0)
            {
                summaryTr = "Temizlenecek kategori seçilmedi.";
                summaryEn = "No categories selected for cleanup.";
                return 0;
            }

            HashSet<string> selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < categoryIds.Count; i++)
            {
                if (!string.IsNullOrEmpty(categoryIds[i]))
                {
                    selected.Add(categoryIds[i]);
                }
            }

            List<CategoryDef> defs = GetCategoryDefinitions();
            for (int i = 0; i < defs.Count; i++)
            {
                CategoryDef def = defs[i];
                if (!selected.Contains(def.Id))
                {
                    continue;
                }

                for (int p = 0; p < def.Paths.Length; p++)
                {
                    CleanDirectorySafe(def.Paths[p], false, ref freedBytes, ref deletedFiles, ref skippedFiles);
                }
            }

            string sizeText = FormatBytes(freedBytes);
            summaryTr = string.Format(
                CultureInfo.InvariantCulture,
                "{0} dosya temizlendi, {1} alan açıldı ({2} kilitli dosya atlandı).",
                deletedFiles,
                sizeText,
                skippedFiles);

            summaryEn = string.Format(
                CultureInfo.InvariantCulture,
                "{0} files cleaned, {1} freed ({2} locked files skipped).",
                deletedFiles,
                sizeText,
                skippedFiles);

            return freedBytes;
        }

        private static void ScanDirectorySafe(string rootPath, ref long totalBytes, ref int totalFiles)
        {
            if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath))
            {
                return;
            }

            Stack<string> stack = new Stack<string>();
            stack.Push(rootPath);

            while (stack.Count > 0)
            {
                string current = stack.Pop();

                try
                {
                    string[] files = Directory.GetFiles(current);
                    for (int i = 0; i < files.Length; i++)
                    {
                        try
                        {
                            FileInfo fi = new FileInfo(files[i]);
                            if (fi.Exists)
                            {
                                totalBytes += fi.Length;
                                totalFiles++;
                            }
                        }
                        catch
                        {
                        }
                    }
                }
                catch
                {
                }

                try
                {
                    string[] subDirs = Directory.GetDirectories(current);
                    for (int i = 0; i < subDirs.Length; i++)
                    {
                        try
                        {
                            FileAttributes attrs = File.GetAttributes(subDirs[i]);
                            if ((attrs & FileAttributes.ReparsePoint) == 0)
                            {
                                stack.Push(subDirs[i]);
                            }
                        }
                        catch
                        {
                        }
                    }
                }
                catch
                {
                }
            }
        }

        private static void CleanDirectorySafe(string dirPath, bool removeSelf, ref long freedBytes, ref int deletedFiles, ref int skippedFiles)
        {
            if (string.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath))
            {
                return;
            }

            try
            {
                string[] files = Directory.GetFiles(dirPath);
                for (int i = 0; i < files.Length; i++)
                {
                    string filePath = files[i];
                    try
                    {
                        FileInfo fi = new FileInfo(filePath);
                        long size = fi.Exists ? fi.Length : 0;
                        if ((fi.Attributes & FileAttributes.ReadOnly) != 0)
                        {
                            fi.Attributes = FileAttributes.Normal;
                        }
                        fi.Delete();
                        freedBytes += size;
                        deletedFiles++;
                    }
                    catch
                    {
                        skippedFiles++;
                    }
                }
            }
            catch
            {
            }

            try
            {
                string[] subDirs = Directory.GetDirectories(dirPath);
                for (int i = 0; i < subDirs.Length; i++)
                {
                    string subDir = subDirs[i];
                    try
                    {
                        FileAttributes attrs = File.GetAttributes(subDir);
                        if ((attrs & FileAttributes.ReparsePoint) != 0)
                        {
                            continue;
                        }
                        CleanDirectorySafe(subDir, true, ref freedBytes, ref deletedFiles, ref skippedFiles);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

            if (removeSelf)
            {
                try
                {
                    if (Directory.GetFiles(dirPath).Length == 0 && Directory.GetDirectories(dirPath).Length == 0)
                    {
                        Directory.Delete(dirPath, false);
                    }
                }
                catch
                {
                }
            }
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes >= 1024L * 1024L * 1024L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.00} GB", bytes / (1024.0 * 1024.0 * 1024.0));
            }
            if (bytes >= 1024L * 1024L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB", bytes / (1024.0 * 1024.0));
            }
            if (bytes >= 1024L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB", bytes / 1024.0);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0} B", bytes);
        }
    }
}
