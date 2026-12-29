using System.Collections.Generic;
using System.Text;
using System.Web;

namespace OpenDreamShared.Interface.DMF;

/// <summary>
/// Reads the parameters of a winset(), such as <c>text="a b";size=10x10</c>. What's in quotes is taken as written, and the rest is
/// URL-encoded. Like BYOND, it skips what it can't read.
/// </summary>
/// <param name="source">The parameters</param>
/// <param name="hasConditions">Whether <c>a=b?c=d:e=f</c> is a condition. Otherwise, those are three settings.</param>
public sealed class DMFWinSetParser(string source, bool hasConditions) {
    private int _index;

    private bool AtEnd => _index >= source.Length;

    public List<DMFWinSet> Parse() {
        var winsets = new List<DMFWinSet>();
        var branch = winsets; // The part of a condition that's being read, or winsets itself outside of one
        bool isNew = true; // False for what's left after a value, such as the b in "a"b

        while (true) {
            SkipWhitespace();
            if (AtEnd)
                return winsets;

            if (source[_index] is ';' or '&' or '=' or '?') {
                branch = winsets;
                isNew |= source[_index++] is ';' or '&';
                continue;
            }

            // A : can also be the start of a name, as in ":map.size"
            if (!isNew && TryRead(':')) {
                isNew = branch != winsets && branch == winsets[^1].TrueStatements;
                branch = isNew ? winsets[^1].FalseStatements! : winsets;
                continue;
            }

            string name = (TryRead(':') ? ":" : "") + ReadWord();
            string value = "";

            SkipWhitespace();
            if (TryRead('=')) {
                SkipWhitespace();
                value = !AtEnd && source[_index] is '"' or '\'' ? ReadString() : ReadWord();
            } else if (!isNew) {
                continue;
            }

            isNew = false;
            SkipWhitespace();

            int split = name.LastIndexOf('.');
            string? element = split == -1 ? null : name[..split];
            string attribute = name[(split + 1)..];

            if (hasConditions && TryRead('?')) { // Conditions don't nest, so this also ends the branch of another one
                winsets.Add(new(element, attribute, value, new(), new()));
                branch = winsets[^1].TrueStatements!;
            } else {
                branch.Add(new(element, attribute, value));
            }
        }
    }

    private string ReadWord() {
        int start = _index;
        while (!AtEnd && !char.IsWhiteSpace(source[_index]) && source[_index] is not (';' or '&' or '=' or '?' or ':'))
            _index++;

        return HttpUtility.UrlDecode(source[start.._index]);
    }

    private string ReadString() {
        char quote = source[_index++];
        var text = new StringBuilder();

        while (!AtEnd && !TryRead(quote)) {
            char c = source[_index++];
            if (c == '\\' && !AtEnd) {
                c = source[_index++] switch {
                    'n' => '\n',
                    't' => '\t',
                    var escaped => escaped
                };
            }

            text.Append(c);
        }

        return text.ToString();
    }

    private bool TryRead(char c) {
        if (AtEnd || source[_index] != c)
            return false;

        _index++;
        return true;
    }

    private void SkipWhitespace() {
        while (!AtEnd && char.IsWhiteSpace(source[_index]))
            _index++;
    }
}
