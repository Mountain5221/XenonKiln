namespace XenonKiln;

/// <summary>Evaluates the MSBuild condition syntax used in project files. Input is already macro-expanded per token.</summary>
internal sealed class Condition
{
    readonly List<string> _tokens = [];
    readonly string _text, _folder;
    readonly Func<string, string> _expand;
    int _at;

    Condition(string text, string folder, Func<string, string> expand)
    {
        (_text, _folder, _expand) = (text, folder, expand);
        for (int i = 0; i < text.Length;)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            int start = i;
            if (c == '\'')
            {
                i = text.IndexOf('\'', i + 1) + 1;
                if (i == 0) throw Bad();
            }
            else if (i + 1 < text.Length && text.Substring(i, 2) is "==" or "!=") i += 2;
            else if (c is '(' or ')' or '!' or ',') i++;
            else if (c == '$') { i = text.IndexOf(')', i) + 1; if (i == 0) throw Bad(); }
            else
            {
                while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '.' or '-')) i++;
                if (i == start) throw Bad();
            }
            _tokens.Add(text[start..i]);
        }
    }

    public static bool IsTrue(string? text, string folder, Func<string, string> expand)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        var condition = new Condition(text, folder, expand);
        bool result = condition.Or();
        return condition._at == condition._tokens.Count ? result : throw condition.Bad();
    }

    UserError Bad() => new($"Can't understand this project condition: {_text}");
    string? Peek => _at < _tokens.Count ? _tokens[_at] : null;
    string Next() => _at < _tokens.Count ? _tokens[_at++] : throw Bad();
    bool Take(string token)
    {
        if (!string.Equals(Peek, token, StringComparison.OrdinalIgnoreCase)) return false;
        _at++;
        return true;
    }

    bool Or() { bool v = And(); while (Take("or")) v |= And(); return v; }
    bool And() { bool v = Not(); while (Take("and")) v &= Not(); return v; }

    bool Not()
    {
        if (Take("!")) return !Not();
        if (Take("(")) { bool v = Or(); return Take(")") ? v : throw Bad(); }
        string token = Next();
        if (Take("("))
        {
            string argument = Value(Next());
            if (!Take(")")) throw Bad();
            if (token.Equals("HasTrailingSlash", StringComparison.OrdinalIgnoreCase)) return argument.EndsWith('\\') || argument.EndsWith('/');
            if (!token.Equals("Exists", StringComparison.OrdinalIgnoreCase)) throw Bad();
            if (argument.Length == 0) return false;
            string path = WinPath.ToHost(WinPath.Full(_folder, argument));
            return File.Exists(path) || Directory.Exists(path);
        }
        string left = Value(token);
        if (Take("==")) return Same(left, Value(Next()));
        if (Take("!=")) return !Same(left, Value(Next()));
        return left.ToLowerInvariant() switch { "true" => true, "false" => false, _ => throw Bad() };
    }

    string Value(string token)
    {
        if (token is "==" or "!=" or "(" or ")" or "!" or ",") throw Bad();
        return _expand(token[0] == '\'' ? token[1..^1] : token);
    }

    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
