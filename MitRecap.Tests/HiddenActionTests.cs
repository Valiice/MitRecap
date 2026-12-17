using MitRecap.Core;
using Xunit;

namespace MitRecap.Tests;

public class HiddenActionTests
{
    private static readonly Dictionary<uint, (string Name, uint Icon)> Actions = new()
    {
        [30] = ("Aetherflow", 300),
        [10] = ("Aetherflow", 100),
        [20] = ("astral Draw", 200),
        [40] = ("Embrace", 400),
    };

    [Fact]
    public void GroupsIdsThatShareANameIntoOneRow()
    {
        var groups = HiddenAction.Group([30, 40, 10, 20], id => Actions[id]);

        Assert.Equal(["Aetherflow", "astral Draw", "Embrace"], groups.Select(g => g.Name));
        Assert.Equal([10u, 30u], groups[0].Ids);
        Assert.Equal(100u, groups[0].Icon);
    }
}
