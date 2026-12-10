using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace StarPlan
{
    internal sealed class PackReadException : Exception
    {
        internal string File { get; }
        internal int Line { get; }

        internal PackReadException(string file, int line, string message) : base(message)
        {
            File = file;
            Line = line;
        }
    }

    internal sealed class CnsDocument
    {
        internal readonly struct Field
        {
            internal readonly string Value;
            internal readonly int Line;

            internal Field(string value, int line)
            {
                Value = value;
                Line = line;
            }
        }

        internal sealed class Section
        {
            internal readonly string Name;
            internal readonly int Line;
            internal readonly Dictionary<string, Field> Fields = new Dictionary<string, Field>(StringComparer.OrdinalIgnoreCase);

            internal Section(string name, int line)
            {
                Name = name;
                Line = line;
            }
        }

        readonly Dictionary<string, Section> sections = new Dictionary<string, Section>(StringComparer.OrdinalIgnoreCase);
        readonly List<Section> order = new List<Section>();
        internal IReadOnlyList<Section> Sections => order;
        internal string File { get; }

        CnsDocument(string file) => File = file;

        internal static CnsDocument Read(string path, string file, Action<PackReadException> recover = null)
        {
            using (var reader = new StreamReader(path, new UTF8Encoding(false, true), false))
                return Read(reader, file, recover);
        }

        internal static CnsDocument ReadText(string text, string file)
        {
            using (var reader = new StringReader(text)) return Read(reader, file, null);
        }

        static CnsDocument Read(TextReader reader, string file, Action<PackReadException> recover)
        {
            var document = new CnsDocument(file);
            int lineNumber = 0;
            Section current = null;
            try
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    lineNumber++;
                    if (lineNumber == 1) line = line.TrimStart('\uFEFF');
                    int comment = line.IndexOf(';');
                    if (comment >= 0 && current != null && IsCoordinateList(current, line, comment))
                        comment = line.IndexOf(";;", StringComparison.Ordinal);
                    if (comment >= 0) line = line.Substring(0, comment);
                    line = line.Trim();
                    if (line.Length == 0) continue;

                    if (line[0] == '[')
                    {
                        if (line[line.Length - 1] != ']')
                        {
                            Reject("段名缺少右方括号");
                            current = null;
                            continue;
                        }
                        string name = line.Substring(1, line.Length - 2).Trim();
                        if (name.Length == 0)
                        {
                            Reject("段名为空");
                            current = null;
                            continue;
                        }
                        if (!document.sections.TryGetValue(name, out current))
                        {
                            current = new Section(name, lineNumber);
                            document.sections.Add(name, current);
                            document.order.Add(current);
                        }
                        continue;
                    }

                    int equals = line.IndexOf('=');
                    if (current == null || equals < 1)
                    {
                        Reject("应在段内写成 名称 = 值");
                        continue;
                    }
                    string key = line.Substring(0, equals).Trim();
                    string value = line.Substring(equals + 1).Trim();
                    current.Fields[key] = new Field(value, lineNumber);
                }
            }
            catch (DecoderFallbackException)
            {
                throw document.Error(lineNumber + 1, "无法按 UTF-8 读入文件");
            }

            if (document.sections.Count == 0)
            {
                lineNumber = 1;
                Reject("文件为空或没有配置段");
            }
            return document;

            void Reject(string reason)
            {
                var error = document.Error(lineNumber, reason);
                if (recover == null) throw error;
                recover(error);
            }
        }

        static bool IsCoordinateList(Section section, string line, int comment)
        {
            string key = section.Name.StartsWith("Lane ", StringComparison.OrdinalIgnoreCase) ? "path" :
                section.Name.StartsWith("Camp ", StringComparison.OrdinalIgnoreCase) ? "positions" : null;
            if (key == null) return false;
            int equals = line.IndexOf('=');
            return equals >= 1 && equals < comment && line.Substring(0, equals).Trim().Equals(key, StringComparison.OrdinalIgnoreCase);
        }

        internal CnsDocument SelectSections(Func<Section, bool> include)
        {
            var result = new CnsDocument(File);
            foreach (var section in order)
            {
                if (!include(section)) continue;
                var copy = new Section(section.Name, section.Line);
                foreach (var field in section.Fields) copy.Fields.Add(field.Key, field.Value);
                result.sections.Add(copy.Name, copy);
                result.order.Add(copy);
            }
            return result;
        }

        internal Section Find(string section) => sections.TryGetValue(section, out var value) ? value : null;

        internal Field Get(string section, string key)
        {
            var match = Find(section);
            return match != null && match.Fields.TryGetValue(key, out var value)
                ? value
                : new Field(null, match?.Line ?? 1);
        }

        internal PackReadException Error(int line, string message) => new PackReadException(File, line, message);
    }
}

