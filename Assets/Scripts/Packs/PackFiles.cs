using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace StarPlan
{
    internal sealed class PackFileException : IOException
    {
        internal PackFileException(string message) : base(message) { }
    }

    internal static class PackFiles
    {
        internal static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

        internal static bool IsReadError(Exception exception) => exception is IOException || exception is InvalidDataException ||
            exception is UnauthorizedAccessException || exception is ArgumentException || exception is NotSupportedException ||
            exception is System.Security.SecurityException;

        internal static string DescribeError(Exception exception)
        {
            if (exception is PackFileException) return exception.Message;
            if (exception is UnauthorizedAccessException || exception is System.Security.SecurityException) return "没有访问权限";
            if (exception is InvalidDataException) return "ZIP 数据损坏或格式不支持";
            if (exception is PathTooLongException) return "路径过长";
            if (exception is FileNotFoundException || exception is DirectoryNotFoundException) return "文件或目录已丢失";
            if (exception is ArgumentException || exception is NotSupportedException) return "路径无效或格式不支持";
            return "无法读取文件或目录";
        }

        internal static string[] Entries(string directory) => Directory.EnumerateFileSystemEntries(directory)
            .OrderBy(Path.GetFileName, NameComparer).ThenBy(Path.GetFileName, StringComparer.Ordinal).ToArray();

        internal static bool IsFolder(string path)
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new PackFileException("包内的链接无法读入：" + Path.GetFileName(path));
            return (attributes & FileAttributes.Directory) != 0;
        }

        internal static string Find(string root, string relative)
        {
            string[] parts = RelativeParts(relative);
            string current = root;
            foreach (string part in parts)
            {
                if (!Directory.Exists(current)) return null;
                var matches = Directory.EnumerateFileSystemEntries(current)
                    .Where(path => NameComparer.Equals(Path.GetFileName(path), part)).ToArray();
                if (matches.Length > 1) throw new PackFileException("同一文件夹内存在仅大小写不同的名称：" + part);
                if (matches.Length == 0) return null;
                current = matches[0];
                IsFolder(current);
            }
            return current;
        }

        internal static string[] RelativeParts(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || path[0] == '/' || path[0] == '\\' || path.Contains(":"))
                throw new PackFileException("路径须相对于包根目录");
            var parts = new List<string>();
            foreach (string item in path.Replace('\\', '/').Split('/'))
            {
                if (item.Length == 0 || item == ".") continue;
                if (item == "..")
                {
                    if (parts.Count == 0) throw new PackFileException("路径超出包根目录");
                    parts.RemoveAt(parts.Count - 1);
                }
                else
                {
                    if (item.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                        item.EndsWith(".", StringComparison.Ordinal) || item.EndsWith(" ", StringComparison.Ordinal))
                        throw new PackFileException("文件名含有不支持的字符或结尾");
                    parts.Add(item);
                }
            }
            if (parts.Count == 0) throw new PackFileException("路径未指向包内文件");
            return parts.ToArray();
        }

        internal static void CopyFolder(string source, string target)
        {
            Directory.CreateDirectory(target);
            var names = new HashSet<string>(NameComparer);
            foreach (string path in Entries(source))
            {
                string name = Path.GetFileName(path);
                if (!names.Add(name)) throw new PackFileException("同一文件夹内存在仅大小写不同的名称：" + name);
                string dest = Path.Combine(target, name);
                if (IsFolder(path)) CopyFolder(path, dest);
                else File.Copy(path, dest);
            }
        }

        internal static void ExtractZip(string zipPath, string target)
        {
            Directory.CreateDirectory(target);
            var paths = new Dictionary<string, string>(NameComparer);
            using (var file = File.OpenRead(zipPath))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Read))
            {
                foreach (var entry in archive.Entries)
                {
                    string name = entry.FullName.Replace('\\', '/');
                    if (name.Length == 0 || name == "./") continue;
                    if (name.Split('/').Contains("..")) throw new PackFileException("ZIP 路径包含上级目录");
                    string[] parts = RelativeParts(name);
                    if ((unchecked((uint)entry.ExternalAttributes) >> 16 & 0xF000) == 0xA000)
                        throw new PackFileException("ZIP 中的链接无法读入：" + string.Join("/", parts));
                    bool directory = name.EndsWith("/", StringComparison.Ordinal);
                    string output = target;
                    string relative = "";
                    for (int i = 0; i < parts.Length; i++)
                    {
                        relative = i == 0 ? parts[i] : relative + "/" + parts[i];
                        if (paths.TryGetValue(relative, out string prior) && !StringComparer.Ordinal.Equals(relative, prior))
                            throw new PackFileException("ZIP 中存在仅大小写不同的名称：" + prior + " / " + relative);
                        paths[relative] = relative;
                        output = Path.Combine(output, parts[i]);
                        if (directory || i < parts.Length - 1) Directory.CreateDirectory(output);
                    }
                    if (directory) continue;
                    using (var input = entry.Open())
                    using (var destination = new FileStream(output, FileMode.CreateNew, FileAccess.Write))
                        input.CopyTo(destination);
                }
            }
        }

        internal static string Fingerprint(string root)
        {
            var joined = new StringBuilder();
            using (var sha256 = SHA256.Create())
            {
                foreach (string path in Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                    .OrderBy(name => name, NameComparer).ThenBy(name => name, StringComparer.Ordinal))
                {
                    string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                    joined.Append(relative.Length).Append(':').Append(relative).Append(':');
                    using (var stream = File.OpenRead(path))
                        joined.Append(Convert.ToBase64String(sha256.ComputeHash(stream)));
                }
                return BitConverter.ToString(sha256.ComputeHash(Encoding.UTF8.GetBytes(joined.ToString()))).Replace("-", "");
            }
        }
    }
}
