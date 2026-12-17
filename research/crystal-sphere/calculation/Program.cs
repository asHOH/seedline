// Crystal Sphere v0.115.0. Derive unconditional placement mass at the top-left of every 2x2 item.
// Coordinates here are zero-based, x increasing right, y increasing down.
// An 11x11 board fits into 121 bits. A position index in the output is 10*y+x.
record struct Box(int X, int Y, UInt128 Bits)
{
    public int Id => Y * 10 + X;
    public bool Free(UInt128 used) => (Bits & used) == 0;
}
class Board
{
    static Box[] Shapes(int width, int height)
    {
        var boxes = new List<Box>();
        for (int y = 0; y <= 11 - height; y++) for (int x = 0; x <= 11 - width; x++)
        {
            UInt128 bits = 0;
            for (int yy = y; yy < y + height; yy++) for (int xx = x; xx < x + width; xx++)
            {
                if (Math.Min(xx, 10 - xx) + Math.Min(yy, 10 - yy) >= 3) bits |= (UInt128)1 << (yy * 11 + xx);
            }
            if ((int)UInt128.PopCount(bits) == width * height) boxes.Add(new Box(x, y, bits));
        }
        return boxes.ToArray();
    }
    static Box[] Relics = Shapes(4, 4), Vials = Shapes(1, 3), Squares = Shapes(2, 2);
    static bool[,] clash = new bool[100, 100];
    static double[][] Analyze(Box relic)
    {
        var probs = Enumerable.Range(0, 3).Select(_ => new double[100]).ToArray();
        var common = probs[0]; var uncommon = probs[1]; var rare = probs[2];
        var v = Vials.Where(b => b.Free(relic.Bits)).ToArray();
        var second = v.Select(b => v.Count(t => t.Free(b.Bits))).ToArray();
        int minR = 100;
        int[] ids = new int[100], d = new int[100], uc = new int[100], rr = new int[100];
        var tmp = new double[100];
        for (int i = 0; i < v.Length; i++) for (int j = i + 1; j < v.Length; j++)
        {
            if (!v[j].Free(v[i].Bits)) continue;
            // Combine the two orders of the 1x3 potions. Their legal choice counts can differ.
            double pr = (1.0 / second[i] + 1.0 / second[j]) / v.Length;
            UInt128 used = relic.Bits | v[i].Bits | v[j].Bits;
            int n = 0;
            foreach (var s in Squares) if (s.Free(used)) ids[n++] = s.Id;
            if (n < 1) throw new Exception();
            for (int a = 0; a < n; a++)
            {
                int m = 0;
                for (int b = 0; b < n; b++) if (!clash[ids[a], ids[b]]) m++;
                d[a] = m;
                if (m < 1) throw new Exception();
            }
            // Group the two orders of Rare Potion and Common Card for later placements.
            for (int ia = 0; ia < n; ia++) for (int ib = ia + 1; ib < n; ib++)
            {
                int a = ids[ia], b = ids[ib];
                if (clash[a, b]) continue;
                double ab = pr / n / d[ia], ba = pr / n / d[ib];
                common[b] += ab; common[a] += ba;
                int m = 0;
                for (int k = 0; k < n; k++)
                {
                    int c = ids[k];
                    if (!clash[a, c] && !clash[b, c]) uc[m++] = c;
                }
                if (m == 0) throw new Exception();
                double pu = (ab + ba) / m;
                // Sum the rare placements for each possible uncommon, normalizing locally.
                for (int k = 0; k < m; k++)
                {
                    int u = uc[k];
                    uncommon[u] += pu;
                    int count = 0;
                    for (int t = 0; t < m; t++)
                    {
                        int z = uc[t];
                        if (!clash[u, z]) rr[count++] = z;
                    }
                    minR = Math.Min(minR, count);
                    if (count == 0) throw new Exception();
                    if (count <= 9) for (int r = 0; r < count; r++)
                    {
                        bool curse = false;
                        for (int s = 0; s < count; s++) if (!clash[rr[r], rr[s]]) { curse = true; break; }
                        if (!curse) throw new Exception("A placement can fail");
                    }
                    // Accumulate locally to minimize rounding error.
                    double p = pu / count;
                    for (int t = 0; t < count; t++) tmp[rr[t]] += p;
                }
                for (int t = 0; t < m; t++) { int z = uc[t]; rare[z] += tmp[z]; tmp[z] = 0; }
            }
        }
        Console.WriteLine($"Relic {relic.X},{relic.Y} min choices for Rare {minR}. Totals {string.Join(" ", probs.Select(a => a.Sum().ToString("F12")))}");
        foreach (var p in probs) if (Math.Abs(p.Sum() - 1) > 1e-9) throw new Exception();
        return probs;
    }

    static void Main()
    {
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        Console.WriteLine($"Valid placements {Relics.Length} relics, {Vials.Length} vials, {Squares.Length} squares. {Shapes(2, 1).Length} dominoes.");
        foreach (var a in Squares) foreach (var b in Squares) clash[a.Id, b.Id] = !b.Free(a.Bits);
        // Reflection preserves all the shapes. Do not transpose the board, since vials are upright.
        var quarter = Relics.Where(b => b.X <= 3 && b.Y <= 3).ToArray();
        var marginals = new double[quarter.Length][][];
        Parallel.For(0, quarter.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i => marginals[i] = Analyze(quarter[i]));
        if (quarter.Length * 4 != Relics.Length) throw new Exception();
        using var output = new StreamWriter("positions.csv");
        output.WriteLine("x,y,common,uncommon,rare");
        foreach (var b in Squares)
        {
            output.Write($"{b.X},{b.Y}");
            for (int k = 0; k < 3; k++)
            {
                double sum = 0;
                foreach (var q in marginals)
                {
                    var z = q[k];
                    int x = b.X, y = b.Y;
                    sum += z[y * 10 + x] + z[y * 10 + 9 - x] + z[(9 - y) * 10 + x] + z[99 - b.Id];
                }
                output.Write($",{sum / Relics.Length:R}");
            }
            output.WriteLine();
        }
    }
}
