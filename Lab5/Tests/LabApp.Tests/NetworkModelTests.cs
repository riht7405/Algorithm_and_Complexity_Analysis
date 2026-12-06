using LabApp.Core.Graphs;
using LabApp.Core.Networks;
using Xunit;

namespace LabApp.Tests;

/// <summary>Задание 2: модель транспортной сети — исток и сток, редактирование,
/// два режима удаления и автоматическое переназначение истока/стока.</summary>
public class NetworkModelTests
{
    /// <summary>Классическая сеть (CLRS): S→A 16, S→B 13, A→C 12, B→A 4, B→D 14, C→B 9, C→T 20, D→C 7, D→T 4.</summary>
    private static NetworkState ClassicNetwork()
    {
        var net = new NetworkState();
        var ids = new Dictionary<string, int>();
        foreach (var (name, x, y) in new (string, double, double)[]
                 {
                     ("S", 90, 310), ("A", 320, 140), ("B", 320, 480),
                     ("C", 620, 150), ("D", 620, 470), ("T", 890, 310),
                 })
            ids[name] = net.AddNode(name, x, y).Id;
        foreach (var (a, b, c) in new (string, string, int)[]
                 {
                     ("S", "A", 16), ("S", "B", 13), ("A", "C", 12), ("B", "A", 4),
                     ("B", "D", 14), ("C", "B", 9), ("C", "T", 20), ("D", "C", 7), ("D", "T", 4),
                 })
            net.AddEdge(ids[a], ids[b], c);
        net.SetSource(Id(net, "S"));
        net.SetSink(Id(net, "T"));
        return net;
    }

    private static int Id(NetworkState net, string name) =>
        net.Graph.Nodes.First(n => n.Name == name).Id;

    // ---------- исток и сток ----------

    [Fact]
    public void AddNode_FirstTwoNodesBecomeSourceAndSink()
    {
        var net = new NetworkState();
        var a = net.AddNode("S", 100, 300).Id;
        Assert.Equal(a, net.SourceId);
        Assert.Equal(0, net.SinkId);
        var b = net.AddNode("T", 800, 300).Id;
        Assert.Equal(b, net.SinkId);
        var c = net.AddNode("M", 500, 300).Id;
        Assert.Equal(a, net.SourceId);
        Assert.Equal(b, net.SinkId);
    }

    [Fact]
    public void SetSource_SameAsSink_IsRejected()
    {
        var net = ClassicNetwork();
        var ex = Assert.Throws<GraphFormatException>(() => net.SetSource(Id(net, "T")));
        Assert.Contains("разными вершинами", ex.Message);
    }

    [Fact]
    public void SetSink_SameAsSource_IsRejected()
    {
        var net = ClassicNetwork();
        var ex = Assert.Throws<GraphFormatException>(() => net.SetSink(Id(net, "S")));
        Assert.Contains("разными вершинами", ex.Message);
    }

    [Fact]
    public void SetSource_ChangesSource_AndReturnsMessage()
    {
        var net = ClassicNetwork();
        string message = net.SetSource(Id(net, "B"));
        Assert.Equal(Id(net, "B"), net.SourceId);
        Assert.Contains("B", message);
    }

    // ---------- рёбра и пропускные способности ----------

    [Fact]
    public void AddEdge_CounterDirections_AreAllowed()
    {
        var net = ClassicNetwork();
        int s = Id(net, "S"), a = Id(net, "A");
        // S→A уже есть (16); встречное A→S — другая дуга, добавляется без ошибок.
        var back = net.AddEdge(a, s, 5);
        Assert.Equal(s, back.To);
        Assert.Equal(5, back.W);
    }

    [Fact]
    public void AddEdge_SameDirectionTwice_IsRejected()
    {
        var net = ClassicNetwork();
        var ex = Assert.Throws<GraphFormatException>(
            () => net.AddEdge(Id(net, "S"), Id(net, "A"), 3));
        Assert.Contains("уже есть", ex.Message);
    }

    [Fact]
    public void SetCapacity_OutOfRange_IsRejected()
    {
        var net = ClassicNetwork();
        var edge = net.EdgeById(net.Graph.Edges[0].Id)!;
        Assert.Throws<GraphFormatException>(() => net.SetCapacity(edge.Id, 0));
        Assert.Throws<GraphFormatException>(() => net.SetCapacity(edge.Id, 1000));
        string message = net.SetCapacity(edge.Id, 777);
        Assert.Equal(777, edge.W);
        Assert.Contains("777", message);
    }

    [Fact]
    public void FlipEdge_SwapsDirection()
    {
        var net = ClassicNetwork();
        var edge = net.Graph.Edges.First(e => e.From == Id(net, "S") && e.To == Id(net, "A"));
        net.FlipEdge(edge.Id);
        Assert.Equal(Id(net, "A"), edge.From);
        Assert.Equal(Id(net, "S"), edge.To);
    }

    // ---------- удаление ----------

    [Fact]
    public void DeleteNodeOnly_ReassignsSourceAndSink()
    {
        var net = ClassicNetwork();
        net.DeleteNodeOnly(Id(net, "S")); // удаляем исток
        Assert.Equal(Id(net, "A"), net.SourceId); // стал первый оставшийся узел
        Assert.NotEqual(net.SourceId, net.SinkId);
    }

    [Fact]
    public void DeleteSinkNode_ReassignsSink()
    {
        var net = ClassicNetwork();
        int oldSink = net.SinkId;
        Assert.Equal(Id(net, "T"), oldSink);
        net.DeleteNodeOnly(oldSink);
        Assert.Equal(Id(net, "D"), net.SinkId); // последний оставшийся узел
        Assert.Equal(Id(net, "S"), net.SourceId);
    }

    [Fact]
    public void CascadePreviewNode_FromSource_FindsHangingPart()
    {
        // Цепочка S→A→C и отдельная ветка S→B: при удалении узла A «висит» только C
        // (B достижим от истока напрямую), в сети CLRS висящей части у A нет — там C
        // достижима через B→D→C.
        var net = ClassicNetwork();
        Assert.Empty(net.CascadePreviewNode(Id(net, "A")));

        var chain = new NetworkState();
        int s = chain.AddNode("S", 90, 310).Id;
        int a = chain.AddNode("A", 450, 300).Id;
        int b = chain.AddNode("B", 450, 480).Id;
        int c = chain.AddNode("C", 830, 300).Id;
        chain.AddEdge(s, a, 5);
        chain.AddEdge(s, b, 5);
        chain.AddEdge(a, c, 5);
        chain.SetSource(s);
        var doomed = chain.CascadePreviewNode(a);
        Assert.Contains(c, doomed);
        Assert.DoesNotContain(b, doomed);
    }

    [Fact]
    public void DeleteNodeCascade_RemovesNodeAndHangingPart()
    {
        var chain = new NetworkState();
        int s = chain.AddNode("S", 90, 310).Id;
        int a = chain.AddNode("A", 450, 300).Id;
        int c = chain.AddNode("C", 830, 300).Id;
        chain.AddEdge(s, a, 5);
        chain.AddEdge(a, c, 5);
        chain.SetSource(s);
        chain.SetSink(c);
        var outcome = chain.DeleteNodeCascade(a);
        Assert.Contains(a, outcome.NodeIds);
        Assert.Contains(c, outcome.NodeIds);
        Assert.Null(chain.NodeById(a));
        Assert.Null(chain.NodeById(c));
        Assert.Equal(s, chain.SourceId); // исток остался
        Assert.NotEqual(a, chain.SinkId); // сток переназначен на оставшийся узел
    }

    [Fact]
    public void DeleteEdgeCascade_WithHangingNodes()
    {
        // Цепочка S→A→T: удаление ребра S→A «отрезает» A и T; исток S остаётся на поле.
        var net = new NetworkState();
        int s = net.AddNode("S", 100, 300).Id;
        int a = net.AddNode("A", 450, 300).Id;
        int t = net.AddNode("T", 800, 300).Id;
        net.AddEdge(s, a, 5);
        net.AddEdge(a, t, 5);
        var doomed = net.CascadePreviewEdge(net.Graph.Edges[0].Id);
        Assert.Contains(a, doomed);
        Assert.Contains(t, doomed);
        var outcome = net.DeleteEdgeCascade(net.Graph.Edges[0].Id);
        var left = net.Graph.Nodes.Select(n => n.Id).ToList();
        Assert.Equal(new List<int> { s }, left);
        Assert.Equal(s, net.SourceId);
        Assert.Equal(s, net.SinkId); // остался один узел — сток совпадает с истоком, поток запустить нельзя
    }
    // ---------- очистка ----------

    [Fact]
    public void Clear_ResetsNetwork()
    {
        var net = ClassicNetwork();
        net.Clear();
        Assert.Empty(net.Graph.Nodes);
        Assert.Empty(net.Graph.Edges);
        Assert.Equal(0, net.SourceId);
        Assert.Equal(0, net.SinkId);
        Assert.Equal(1, net.Graph.SeqNode);
    }
}
