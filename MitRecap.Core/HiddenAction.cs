namespace MitRecap.Core;

public sealed record HiddenAction(string Name, uint Icon, IReadOnlyList<uint> Ids)
{
    public static List<HiddenAction> Group(IEnumerable<uint> ids, Func<uint, (string Name, uint Icon)> info) =>
        ids.Order()
            .Select(id => (Id: id, Info: info(id)))
            .GroupBy(a => a.Info.Name)
            .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new HiddenAction(g.Key, g.First().Info.Icon, g.Select(a => a.Id).ToList()))
            .ToList();
}
