namespace StarvingDisk.Services;

public readonly record struct MapRectangle(int Index, double X, double Y, double Width, double Height);

public static class TreemapLayout
{
    public static IReadOnlyList<MapRectangle> Calculate(IReadOnlyList<long> weights, double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0) return [];
        var items = weights.Select((w, i) => (Weight: (decimal)Math.Max(0, w), Index: i))
            .Where(p => p.Weight > 0).OrderByDescending(p => p.Weight).ToArray();
        if (items.Length == 0) return [];
        var sums = new decimal[items.Length + 1];
        for (var i = 0; i < items.Length; i++) sums[i + 1] = sums[i] + items[i].Weight;
        var result = new List<MapRectangle>(items.Length);
        void Split(int start, int end, double x, double y, double w, double h)
        {
            if (end - start == 1) { result.Add(new(items[start].Index, x, y, w, h)); return; }
            var total = sums[end] - sums[start];
            var middle = start + 1;
            while (middle < end - 1 && Math.Abs((sums[middle + 1] - sums[start]) - total / 2) < Math.Abs((sums[middle] - sums[start]) - total / 2)) middle++;
            var fraction = (double)((sums[middle] - sums[start]) / total);
            if (w >= h)
            {
                var left = w * fraction;
                Split(start, middle, x, y, left, h);
                Split(middle, end, x + left, y, w - left, h);
            }
            else
            {
                var top = h * fraction;
                Split(start, middle, x, y, w, top);
                Split(middle, end, x, y + top, w, h - top);
            }
        }
        Split(0, items.Length, 0, 0, width, height);
        return result;
    }
}
