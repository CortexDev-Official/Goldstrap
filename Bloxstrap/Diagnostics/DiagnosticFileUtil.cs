using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Bloxstrap.Diagnostics
{
    public static class DiagnosticFileUtil
    {
        public static string Sha256Hex(string path)
        {
            using var sha = SHA256.Create();
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
        }

        public static string Sha256HexOfText(string text)
        {
            using var sha = SHA256.Create();
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            return Convert.ToHexString(sha.ComputeHash(bytes)).ToLowerInvariant();
        }

        public static void WriteAllTextAtomic(string path, string text)
        {
            string? directory = Path.GetDirectoryName(path);

            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                ReplaceFile(temp, path);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }

        public static void CopyAtomic(string source, string destination)
        {
            string? directory = Path.GetDirectoryName(destination);

            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                File.Copy(source, temp, true);
                ReplaceFile(temp, destination);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }

        private static void ReplaceFile(string temp, string destination)
        {
            if (File.Exists(destination))
            {
                try
                {
                    File.SetAttributes(destination, FileAttributes.Normal);
                }
                catch (Exception)
                {
                }
            }

            File.Move(temp, destination, true);
        }

        public static string NormalizeRelative(string path) => path.Replace('\\', '/').TrimStart('/');

        public static bool IsInsideDirectory(string root, string fullPath)
        {
            string rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
            string pathFull = Path.GetFullPath(fullPath);

            return pathFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase);
        }
    }
}
