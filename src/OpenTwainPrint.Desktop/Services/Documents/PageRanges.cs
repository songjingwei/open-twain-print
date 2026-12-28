namespace OpenTwainPrint.Desktop.Services.Documents;

internal static class PageRanges
{
    public static IReadOnlyList<int> Resolve(int pageCount, string? pageRange, int? currentPage)
    {
        if (pageCount <= 0)
            throw new DocumentException("没有可打印的页面");
        if (currentPage is int cur)
        {
            if (cur < 1 || cur > pageCount)
                throw new DocumentException("当前页无效");
            return [cur - 1];
        }

        if (string.IsNullOrWhiteSpace(pageRange))
            return Enumerable.Range(0, pageCount).ToArray();

        var list = new List<int>();
        var seen = new HashSet<int>();
        foreach (var part in pageRange.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var dash = part.IndexOf('-');
            if (dash < 0)
            {
                Add(ParseOne(part, pageCount), list, seen);
                continue;
            }

            var from = ParseOne(part[..dash], pageCount);
            var to = ParseOne(part[(dash + 1)..], pageCount);
            if (from > to)
                (from, to) = (to, from);
            for (var i = from; i <= to; i++)
                Add(i, list, seen);
        }

        if (list.Count == 0)
            throw new DocumentException("页码范围无效");
        return list;
    }

    private static void Add(int oneBased, List<int> list, HashSet<int> seen)
    {
        var i = oneBased - 1;
        if (seen.Add(i))
            list.Add(i);
    }

    private static int ParseOne(string raw, int pageCount)
    {
        if (!int.TryParse(raw, out var n) || n < 1 || n > pageCount)
            throw new DocumentException("页码范围无效");
        return n;
    }
}
