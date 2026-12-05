using LabApp.Core.Graphs;
using Xunit;

namespace LabApp.Tests;

/// <summary>Задание 1: операции редактирования графа — добавление, переименование,
/// смена веса и типа, удаление в двух режимах, предпросмотр «висящей» части.</summary>
public class GraphModelTests
{
    private static GraphState CityGraph()
    {
        var g = new GraphState();
        var ids = new Dictionary<string, int>();
        var coords = new (string Name, double X, double Y)[]
        {
            ("A", 130, 310), ("B", 330, 140), ("C", 330, 480),
            ("D", 560, 110), ("E", 590, 330), ("F", 840, 250),
        };
        foreach (var (name, x, y) in coords)
            ids[name] = g.AddNode(name, x, y).Id;
        var edges = new (string A, string B, int W)[]
        {
            ("A", "B", 4), ("A", "C", 2), ("B", "D", 5), ("B", "E", 7),
            ("C", "E", 4), ("D", "E", 3), ("E", "F", 6), ("D", "F", 8),
        };
        foreach (var (a, b, w) in edges)
            g.AddEdge(ids[a], ids[b], w);
        return g;
    }

    private static GraphState TreeGraph()
    {
        var g = new GraphState();
        var ids = new Dictionary<string, int>();
        foreach (var name in new[] { "R", "A", "B", "C", "D", "E", "F" })
            ids[name] = g.AddNode(name, 470, 80 + 45 * ids.Count).Id;
        var edges = new (string A, string B, int W)[]
        {
            ("R", "A", 3), ("R", "B", 5), ("R", "C", 2),
            ("A", "D", 4), ("A", "E", 1), ("C", "F", 6),
        };
        foreach (var (a, b, w) in edges)
            g.AddEdge(ids[a], ids[b], w);
        return g;
    }

    private static int Id(GraphState g, string name) => g.Nodes.First(n => n.Name == name).Id;

    private static GraphEdge FindEdge(GraphState g, string a, string b)
    {
        int ia = Id(g, a);
        int ib = Id(g, b);
        return g.Edges.First(e =>
            (e.From == ia && e.To == ib) || (e.From == ib && e.To == ia));
    }

    // ---------- вершины ----------

    [Fact]
    public void AddNode_PicksNextNumericName()
    {
        var g = new GraphState();
        g.AddNode("5", 10, 10);
        Assert.Equal("6", g.NextNodeName());
        g.AddNode(null, 20, 20);
        Assert.Equal("6", g.Nodes[1].Name);
        g.AddNode("слон", 30, 30);
        Assert.Equal("7", g.NextNodeName()); // числовые имена учитываются, текстовые — нет
    }

    [Fact]
    public void AddNode_TrimsCoordinatesToCanvas()
    {
        var g = new GraphState();
        var n = g.AddNode("A", -50, 5000);
        Assert.Equal(45, n.X);
        Assert.Equal(575, n.Y);
    }

    [Theory]
    [InlineData("", "Имя вершины не может быть пустым")]
    [InlineData("   ", "Имя вершины не может быть пустым")]
    [InlineData("очень-длинное-имя", "максимум 12 символов")]
    public void AddNode_RejectsBadNames(string? name, string errorPart)
    {
        var g = new GraphState();
        var ex = Assert.Throws<GraphFormatException>(() => g.AddNode(name, 0, 0));
        Assert.Contains(errorPart, ex.Message);
    }

    [Fact]
    public void AddNode_RejectsDuplicateName()
    {
        var g = CityGraph();
        var ex = Assert.Throws<GraphFormatException>(() => g.AddNode("A", 0, 0));
        Assert.Contains("уже есть", ex.Message);
    }

    [Fact]
    public void AddNode_RejectsMoreThan30()
    {
        var g = new GraphState();
        for (int i = 0; i < 30; i++)
            g.AddNode((i + 1).ToString(), 10, 10);
        var ex = Assert.Throws<GraphFormatException>(() => g.AddNode(null, 10, 10));
        Assert.Contains("максимум 30", ex.Message);
    }

    [Fact]
    public void RenameNode_ChangesName_AndValidates()
    {
        var g = CityGraph();
        int aId = Id(g, "A");
        Assert.Contains("переименована", g.RenameNode(aId, "Альфа"));
        Assert.Equal("Альфа", g.NodeById(aId)!.Name);
        Assert.Contains("уже есть", Assert.Throws<GraphFormatException>(() => g.RenameNode(aId, "B")).Message);
        Assert.Contains("пустым", Assert.Throws<GraphFormatException>(() => g.RenameNode(aId, " ")).Message);
    }

    // ---------- рёбра ----------

    [Fact]
    public void AddEdge_RejectsLoop()
    {
        var g = CityGraph();
        var ex = Assert.Throws<GraphFormatException>(() => g.AddEdge(Id(g, "A"), Id(g, "A")));
        Assert.Contains("Петля", ex.Message);
    }

    [Fact]
    public void AddEdge_RejectsDuplicate_InBothOrders()
    {
        var g = CityGraph();
        var ex = Assert.Throws<GraphFormatException>(() => g.AddEdge(Id(g, "B"), Id(g, "A"), 9));
        Assert.Contains("уже есть", ex.Message);
    }

    [Fact]
    public void AddEdge_RejectsBadWeight()
    {
        var g = CityGraph();
        foreach (int w in new[] { 0, -1, 1000 })
        {
            var ex = Assert.Throws<GraphFormatException>(() => g.AddEdge(Id(g, "A"), Id(g, "F"), w));
            Assert.Contains("Вес ребра", ex.Message);
        }
    }

    [Fact]
    public void AddEdge_NormalizesUndirectedPair()
    {
        var g = new GraphState { Directed = false };
        var a = g.AddNode("A", 0, 0).Id;
        var b = g.AddNode("B", 10, 10).Id;
        g.AddEdge(b, a, 2); // b > a — пара хранится как (a, b)
        Assert.Equal((a, b), (g.Edges[0].From, g.Edges[0].To));
    }

    [Fact]
    public void SetWeight_ValidatesRange()
    {
        var g = CityGraph();
        int id = g.Edges[0].Id;
        Assert.Contains("изменён на 99", g.SetWeight(id, 99));
        Assert.Equal(99, g.Edges[0].W);
        Assert.Contains("Вес ребра", Assert.Throws<GraphFormatException>(() => g.SetWeight(id, 0)).Message);
    }

    [Fact]
    public void FlipEdge_ReversesDirection_OnlyForDirected()
    {
        var g = CityGraph();
        int id = g.Edges[0].Id;
        Assert.Throws<GraphFormatException>(() => g.FlipEdge(id)); // неориентированный — разворачивать нечего
        g.SetDirected(true);
        int from = g.Edges[0].From;
        int to = g.Edges[0].To;
        Assert.Contains("развёрнуто", g.FlipEdge(id));
        Assert.Equal((to, from), (g.Edges[0].From, g.Edges[0].To));
    }

    [Fact]
    public void SetDirected_RejectsReverseEdges()
    {
        var g = new GraphState { Directed = true };
        var a = g.AddNode("A", 0, 0).Id;
        var b = g.AddNode("B", 10, 10).Id;
        g.AddEdge(a, b, 1);
        g.AddEdge(b, a, 2);
        var ex = Assert.Throws<GraphFormatException>(() => g.SetDirected(false));
        Assert.Contains("встречные рёбра", ex.Message);
        Assert.Contains("A→B и B→A", ex.Message);
    }

    [Fact]
    public void SetDirected_SwitchesType()
    {
        var g = CityGraph();
        Assert.Contains("ориентированный", g.SetDirected(true));
        Assert.True(g.Directed);
        Assert.Contains("неориентированный", g.SetDirected(false));
        Assert.False(g.Directed);
    }

    [Fact]
    public void Clear_RemovesAll_ButKeepsType()
    {
        var g = CityGraph();
        g.SetDirected(true);
        Assert.Contains("очищен", g.Clear());
        Assert.Empty(g.Nodes);
        Assert.Empty(g.Edges);
        Assert.True(g.Directed);
        Assert.Equal(1, g.SeqNode);
    }

    // ---------- удаление: два режима ----------

    [Fact]
    public void DeleteNodeOnly_RemovesNodeAndItsEdges()
    {
        var g = CityGraph();
        int beforeEdges = g.Edges.Count;
        int eId = Id(g, "E");
        var outcome = g.DeleteNodeOnly(eId);
        Assert.Equal([eId], outcome.NodeIds);
        // рёбра E: B-E, C-E, D-E, E-F — 4 штуки
        Assert.Equal(4, outcome.EdgeIds.Count);
        Assert.Equal(beforeEdges - 4, g.Edges.Count);
        Assert.Null(g.NodeById(eId));
    }

    [Fact]
    public void DeleteNodeOnly_ThrowsForUnknownNode()
    {
        var g = CityGraph();
        Assert.Throws<GraphFormatException>(() => g.DeleteNodeOnly(9999));
    }

    [Fact]
    public void CascadePreviewNode_FindsHangingPart()
    {
        var g = TreeGraph();
        int root = Id(g, "R");
        // D и E держатся только на A — при удалении «с потомками» исчезнут
        var doomed = g.CascadePreviewNode(Id(g, "A"), root);
        Assert.Equal(new[] { Id(g, "D"), Id(g, "E") }, doomed.OrderBy(i => i).ToArray());
        // у R в корне «висит» вся компонента, кроме R
        var all = g.CascadePreviewNode(root, root);
        Assert.Equal(6, all.Count);
        Assert.DoesNotContain(root, all);
    }

    [Fact]
    public void DeleteNodeCascade_RemovesHangingSubtree()
    {
        var g = TreeGraph();
        int beforeNodes = g.Nodes.Count;
        var namesBefore = g.Nodes.ToDictionary(n => n.Id, n => n.Name);
        var outcome = g.DeleteNodeCascade(Id(g, "A"), Id(g, "R"));
        Assert.Equal(3, outcome.NodeIds.Count);      // A, D, E
        Assert.Equal(3, outcome.EdgeIds.Count);      // R-A, A-D, A-E
        Assert.Equal(beforeNodes - 3, g.Nodes.Count);
        Assert.Null(g.NodeById(outcome.NodeIds[0]));
        Assert.Contains("Удалены вершины: A, D, E",
            GraphState.DeleteMessage(outcome, id => namesBefore.GetValueOrDefault(id)));
    }

    [Fact]
    public void DeleteEdgeOnly_RemovesSingleEdge()
    {
        var g = CityGraph();
        int id = g.Edges[0].Id;
        var outcome = g.DeleteEdgeOnly(id);
        Assert.Empty(outcome.NodeIds);
        Assert.Equal([id], outcome.EdgeIds);
        Assert.Contains("Ребро удалено", GraphState.DeleteMessage(outcome, _ => null));
    }

    [Fact]
    public void CascadePreviewEdge_FindsDetachedPart()
    {
        var g = TreeGraph();
        int root = Id(g, "R");
        // ребро R-A: без него от R отваливается {A, D, E}
        var edgeRA = FindEdge(g, "R", "A");
        Assert.Equal(new[] { Id(g, "A"), Id(g, "D"), Id(g, "E") },
            g.CascadePreviewEdge(edgeRA.Id, root).OrderBy(i => i).ToArray());
        // ребро R-B: без него отваливается только B
        var edgeRB = FindEdge(g, "R", "B");
        Assert.Equal([Id(g, "B")], g.CascadePreviewEdge(edgeRB.Id, root));
    }

    [Fact]
    public void DeleteEdgeCascade_RemovesEdgeAndDetachedPart()
    {
        var g = TreeGraph();
        var namesBefore = g.Nodes.ToDictionary(n => n.Id, n => n.Name);
        var edgeRA = FindEdge(g, "R", "A");
        var outcome = g.DeleteEdgeCascade(edgeRA.Id, Id(g, "R"));
        Assert.Equal(3, outcome.NodeIds.Count); // A, D, E
        Assert.Equal(3, outcome.EdgeIds.Count); // R-A, A-D, A-E
        Assert.Contains("Удалены вершины: A, D, E",
            GraphState.DeleteMessage(outcome, id => namesBefore.GetValueOrDefault(id)));
    }

    [Fact]
    public void DeleteNodeCascade_OnDirectedGraph_FollowsArrows()
    {
        // ориентированный: S→A, A→B; каскад от A уносит B, но не S
        var g = new GraphState { Directed = true };
        var s = g.AddNode("S", 0, 0).Id;
        var a = g.AddNode("A", 10, 10).Id;
        var b = g.AddNode("B", 20, 20).Id;
        g.AddEdge(s, a, 1);
        g.AddEdge(a, b, 1);
        var outcome = g.DeleteNodeCascade(a, s);
        Assert.Equal(new[] { a, b }, outcome.NodeIds);
        Assert.Single(g.Nodes);
    }

    // ---------- достижимость и соседи ----------

    [Fact]
    public void Reachable_FollowsArrowsOnlyInDirectedGraph()
    {
        var g = new GraphState { Directed = true };
        var a = g.AddNode("A", 0, 0).Id;
        var b = g.AddNode("B", 10, 10).Id;
        g.AddEdge(a, b, 1);
        Assert.Equal([a, b], g.Reachable(a).OrderBy(i => i));
        Assert.Equal([b], g.Reachable(b));
    }

    [Fact]
    public void WeakReach_IgnoresArrows()
    {
        var g = new GraphState { Directed = true };
        var a = g.AddNode("A", 0, 0).Id;
        var b = g.AddNode("B", 10, 10).Id;
        g.AddEdge(a, b, 1);
        Assert.Equal([a, b], g.WeakReach(b).OrderBy(i => i));
    }

    [Fact]
    public void NeighborsOf_OrdersByNodeList()
    {
        var g = CityGraph();
        var names = g.NeighborsOf(Id(g, "B")).Select(p => p.Node.Name).ToArray();
        Assert.Equal(new[] { "A", "D", "E" }, names);
    }
}
