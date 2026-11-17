using System.Globalization;
using System.Text;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

/// <summary>Words are combined with AND; quotes preserve phrases and - excludes a term.</summary>
public sealed class FileSearchQuery
{
    private readonly List<(string Text, bool Exclude)> _terms = [];
    private static readonly CompareInfo Comparer = CultureInfo.InvariantCulture.CompareInfo;
    private const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    public static FileSearchQuery Parse(string? text)
    {
        var query = new FileSearchQuery();
        var buffer = new StringBuilder();
        var quoted = false;
        void Commit()
        {
            if (buffer.Length == 0) return;
            var term = buffer.ToString(); buffer.Clear();
            var excluded = term.Length > 1 && term[0] == '-';
            query._terms.Add((excluded ? term[1..] : term, excluded));
        }
        foreach (var ch in text ?? "")
        {
            if (ch == '"') quoted = !quoted;
            else if (char.IsWhiteSpace(ch) && !quoted) Commit();
            else buffer.Append(ch);
        }
        Commit();
        return query;
    }

    public bool Matches(FileItem file)
    {
        bool Contains(string? text, string term) => text is not null && Comparer.IndexOf(text, term, Options) >= 0;
        foreach (var term in _terms)
        {
            var found = Contains(file.Name, term.Text) || Contains(file.FullPath, term.Text) ||
                Contains(file.RelativePath, term.Text) || Contains(file.Extension, term.Text) ||
                Contains(file.ProjectName, term.Text) || Contains(file.Reason, term.Text);
            if (term.Exclude ? found : !found) return false;
        }
        return true;
    }
}
