using System;
using System.Collections.Generic;
using System.Text;

namespace OcrCad.Core.Annotation
{
    /// <summary>Configurable symbol normalization applied before role-specific handling.</summary>
    public sealed class SymbolMap
    {
        private readonly Dictionary<string, string> _map = new Dictionary<string, string>(StringComparer.Ordinal);

        public SymbolMap()
        {
            _map["φ"] = "Φ";
            _map["ø"] = "Φ";
            _map["⌀"] = "Φ";
            _map["∅"] = "Φ";
            _map["Ø"] = "Φ";
            _map["º"] = "°";
            _map["℃"] = "°C";
            _map["%%c"] = "Φ";
            _map["%%C"] = "Φ";
            _map["%%d"] = "°";
            _map["%%D"] = "°";
            _map["%%p"] = "±";
            _map["%%P"] = "±";
        }

        public void Set(string from, string to)
        {
            if (!string.IsNullOrEmpty(from)) _map[from] = to ?? "";
        }

        public string Apply(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var sb = new StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] == '%' && i + 2 < text.Length && text[i + 1] == '%')
                {
                    string key = text.Substring(i, 3);
                    string mapped;
                    if (_map.TryGetValue(key, out mapped))
                    {
                        sb.Append(mapped);
                        i += 3;
                        continue;
                    }
                }

                char c = text[i];
                if (c >= '\uFF10' && c <= '\uFF19')
                {
                    sb.Append((char)('0' + (c - '\uFF10')));
                    i++;
                    continue;
                }

                if (c >= '\uFF21' && c <= '\uFF3A')
                {
                    sb.Append((char)('A' + (c - '\uFF21')));
                    i++;
                    continue;
                }

                if (c >= '\uFF41' && c <= '\uFF5A')
                {
                    sb.Append((char)('a' + (c - '\uFF41')));
                    i++;
                    continue;
                }

                string single;
                if (_map.TryGetValue(c.ToString(), out single))
                {
                    sb.Append(single);
                    i++;
                    continue;
                }

                sb.Append(c);
                i++;
            }

            return sb.ToString();
        }
    }
}
