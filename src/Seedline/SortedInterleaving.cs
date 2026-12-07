namespace Seedline;

internal static class SortedInterleaving
{
    internal static T[] Merge<T>(string seed, IReadOnlyList<T> first, RandomAddress firstAddress,
        IReadOnlyList<T> second, RandomAddress secondAddress, IComparer<T> tieBreaker)
    {
        IEnumerable<(T Item, double Priority)> Assign(IReadOnlyList<T> items, RandomAddress address)
        {
            var priorities = Enumerable.Range(0, items.Count)
                .Select(i => AddressRandom.Unit(AddressRandom.UInt64(seed, address.At(i)))).Order();
            return items.Zip(priorities);
        }
        return Assign(first, firstAddress).Concat(Assign(second, secondAddress))
            .OrderBy(p => p.Priority).ThenBy(p => p.Item, tieBreaker).Select(p => p.Item).ToArray();
    }
}
