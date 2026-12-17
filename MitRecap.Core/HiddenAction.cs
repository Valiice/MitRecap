namespace MitRecap.Core;

// One name can cover several action ids (PvE, PvP and job variants), so the hidden list shows and unhides them together.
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
