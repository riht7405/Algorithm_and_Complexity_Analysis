using LabApp.Core.Graphs;
using Xunit;

namespace LabApp.Tests;

/// <summary>Задание 1: пошаговые обходы BFS/DFS — порядок обхода, снимки состояния,
/// рёбра дерева обхода, продолжение по компонентам и понятные ошибки.</summary>
public class TraversalTests
{
    /// <summary>Связный взвешенный граф из пресета «city»: A–B4, A–C2, B–D5, B–E7, C–E4, D–E3, E–F6, D–F8.</summary>
    private static (GraphState G, Dictionary<string, int> Ids) CityGraph()
    {
        var g = new GraphState();
        var ids = new Dictionary<string, int>();
        foreach (var name in new[] { "A", "B", "C", "D", "E", "F" })
            ids[name] = g.AddNode(name, 100 + 80 * ids.Count, 300).Id;
        foreach (var (a, b, w) in new (string, string, int)[]
                 { ("A","B",4), ("A","C",2), ("B","D",5), ("B","E",7), ("C","E",4), ("D","E",3), ("E","F",6), ("D","F",8) })
            g.AddEdge(ids[a], ids[b], w);
        return (g, ids);
    }

    private static string[] OrderNames(GraphState g, IReadOnlyList<int> order) =>
        order.Select(id => g.NodeById(id)!.Name).ToArray();

    [Fact]
    public void Bfs_CityGraph_VisitsInBreadthOrder()
    {
        var (g, ids) = CityGraph();
        var steps = Traversal.BuildBfsSteps(g, ids["A"]);
        var final = steps[^1];
        Assert.Equal("done", final.Kind);
        Assert.Equal(new[] { "A", "B", "C", "D", "E", "F" }, OrderNames(g, final.Order));
    }

    [Fact]
    public void Dfs_CityGraph_GoesDeepFirst()
    {
        var (g, ids) = CityGraph();
        var steps = Traversal.BuildDfsSteps(g, ids["A"]);
        var final = steps[^1];
        Assert.Equal(new[] { "A", "B", "D", "E", "C", "F" }, OrderNames(g, final.Order));
    }

    [Fact]
    public void Bfs_WeightsDoNotAffectOrder()
    {
        var (g, ids) = CityGraph();
        // у A два соседа: B (вес 4) и C (вес 2) — BFS идёт по порядку вершин, а не по весам
        var steps = Traversal.BuildBfsSteps(g, ids["A"]);
        Assert.Contains(steps, s => s.Kind == "enqueue" && s.Text.Contains("B (ребро весом 4)"));
        Assert.Contains(steps, s => s.Kind == "enqueue" && s.Text.Contains("C (ребро весом 2)"));
    }

    [Fact]
    public void Bfs_FirstStepIsStart_LastIsDone()
    {
        var (g, ids) = CityGraph();
        var steps = Traversal.BuildBfsSteps(g, ids["A"]);
        Assert.Equal("start", steps[0].Kind);
        Assert.Equal(ids["A"], steps[0].CurId);
        Assert.Contains("Старт", steps[0].Text);
        Assert.Equal("done", steps[^1].Kind);
        Assert.Contains("Обход в ширину завершён", steps[^1].Text);
    }

    [Fact]
    public void Bfs_DoneStep_ShowsTotalWeightOfTraversedEdges()
    {
        var (g, ids) = CityGraph();
        var steps = Traversal.BuildBfsSteps(g, ids["A"]);
        var final = steps[^1];
        // Дерево обхода BFS: A–B (4) + A–C (2) + B–D (5) + B–E (7) + D–F (8) = 26
        Assert.Equal(5, final.TreeEdges.Count);
        Assert.Equal(26, final.TreeWeight);
        Assert.Contains("Пройдено рёбер: 5", final.Text);
        Assert.Contains("суммарный вес пройденных рёбер — 26", final.Text);
    }

    [Fact]
    public void Bfs_TreeWeightGrowsWithEachTraversedEdge()
    {
        var (g, ids) = CityGraph();
        var steps = Traversal.BuildBfsSteps(g, ids["A"]);
        // после первого пройденного ребра A–B (4) вес 4, после A–C (2) — уже 6
        var enqueueB = steps.First(s => s.Kind == "enqueue" && s.Text.Contains("B (ребро весом 4)"));
        var enqueueC = steps.First(s => s.Kind == "enqueue" && s.Text.Contains("C (ребро весом 2)"));
        Assert.Equal(4, enqueueB.TreeWeight);
        Assert.Equal(6, enqueueC.TreeWeight);
    }

    [Fact]
    public void Dfs_DoneStep_ShowsTotalWeightOfTraversedEdges()
    {
        var (g, ids) = CityGraph();
        var steps = Traversal.BuildDfsSteps(g, ids["A"]);
        var final = steps[^1];
        // Дерево обхода DFS: A–B (4) + B–D (5) + D–E (3) + E–C (4) + E–F (6) = 22
        Assert.Equal(5, final.TreeEdges.Count);
        Assert.Equal(22, final.TreeWeight);
        Assert.Contains("Пройдено рёбер: 5", final.Text);
        Assert.Contains("суммарный вес пройденных рёбер — 22", final.Text);
    }

    [Fact]
    public void Bfs_SingleNode_TotalWeightIsZero()
    {
        var g = new GraphState();
        var a = g.AddNode("A", 100, 300).Id;
        var steps = Traversal.BuildBfsSteps(g, a);
        Assert.Equal(0, steps[^1].TreeWeight);
        Assert.Contains("Пройдено рёбер: 0", steps[^1].Text);
    }

    [Fact]
    public void Dfs_HasPushAndPopSteps()
    {
        var (g, ids) = CityGraph();
        var steps = Traversal.BuildDfsSteps(g, ids["A"]);
        Assert.Contains(steps, s => s.Kind == "push" && s.CurId == ids["C"]);
        Assert.Contains(steps, s => s.Kind == "pop" && s.Text.Contains("стек пуст"));
        // последний push — F
        var lastPush = steps.Last(s => s.Kind == "push");
        Assert.Equal(ids["F"], lastPush.CurId);
    }

    [Fact]
    public void Bfs_TreeEdgesSpanAllVisitedNodes()
    {
        var (g, ids) = CityGraph();
        var steps = Traversal.BuildBfsSteps(g, ids["A"]);
        Assert.Equal(5, steps[^1].TreeEdges.Count); // 6 вершин — 1 компонента
    }

    [Fact]
    public void Steps_SnapshotsGrowMonotonically()
    {
        var (g, ids) = CityGraph();
        foreach (var steps in new[] { Traversal.BuildBfsSteps(g, ids["A"]), Traversal.BuildDfsSteps(g, ids["A"]) })
        {
            int prevVisited = 0, prevOrder = 0;
            foreach (var s in steps)
            {
                Assert.True(s.Visited.Count >= prevVisited, "посещённые не должны уменьшаться");
                Assert.True(s.Order.Count >= prevOrder, "порядок обхода не должен уменьшаться");
                prevVisited = s.Visited.Count;
                prevOrder = s.Order.Count;
            }
            // в финальном шаге всё сошлось
            var final = steps[^1];
            Assert.Equal(final.Order.Count, final.Visited.Count);
        }
    }

    [Fact]
    public void Bfs_QueueSnapshot_MatchesAgenda()
    {
        var (g, ids) = CityGraph();
        var steps = Traversal.BuildBfsSteps(g, ids["A"]);
        var dequeues = steps.Where(s => s.Kind == "dequeue").ToList();
        // A извлечена первой: в момент снимка её соседи ещё не в очереди
        Assert.Contains("Достаём из очереди вершину A", dequeues[0].Text);
        Assert.Empty(dequeues[0].Agenda);
        // после извлечения B в очереди осталась C
        Assert.Contains("Достаём из очереди вершину B", dequeues[1].Text);
        Assert.Contains("в очереди ещё", dequeues[1].Text);
        Assert.Equal([ids["C"]], dequeues[1].Agenda);
    }

    [Fact]
    public void Bfs_DisconnectedGraph_ContinuesWithNewComponent()
    {
        var g = new GraphState();
        var a = g.AddNode("A", 0, 0).Id;
        var b = g.AddNode("B", 10, 10).Id;
        var x = g.AddNode("X", 20, 20).Id;
        var y = g.AddNode("Y", 30, 30).Id;
        g.AddEdge(a, b, 1);
        g.AddEdge(x, y, 2);
        var steps = Traversal.BuildBfsSteps(g, a);
        Assert.Contains(steps, s => s.Kind == "restart" && s.Text.Contains("X") && s.Text.Contains("компонента"));
        Assert.Equal(new[] { "A", "B", "X", "Y" }, OrderNames(g, steps[^1].Order));
    }

    [Fact]
    public void Dfs_DisconnectedGraph_RestartsToo()
    {
        var g = new GraphState();
        var a = g.AddNode("A", 0, 0).Id;
        var x = g.AddNode("X", 30, 30).Id;
        var y = g.AddNode("Y", 40, 40).Id;
        g.AddEdge(x, y, 1);
        var steps = Traversal.BuildDfsSteps(g, a);
        Assert.Contains(steps, s => s.Kind == "restart");
        Assert.Equal(new[] { "A", "X", "Y" }, OrderNames(g, steps[^1].Order));
    }

    [Fact]
    public void Bfs_DirectedGraph_FollowsArrowsOnly()
    {
        var g = new GraphState { Directed = true };
        var s = g.AddNode("S", 0, 0).Id;
        var a = g.AddNode("A", 10, 10).Id;
        var b = g.AddNode("B", 20, 20).Id;
        g.AddEdge(s, a, 1);
        g.AddEdge(b, s, 1); // в S можно только «войти»
        var steps = Traversal.BuildBfsSteps(g, s);
        // A достижима по стрелке; B — отдельная компонента: из B стрелка ведёт В S, но не наоборот
        Assert.Equal(new[] { "S", "A", "B" }, OrderNames(g, steps[^1].Order));
        Assert.Contains(steps, st => st.Kind == "restart" && st.Text.Contains("B"));
        // из S не дошли до B напрямую
        Assert.DoesNotContain(steps.Where(x => x.Kind == "enqueue"), x => x.Text.Contains("B (ребро весом 1)"));
    }

    [Fact]
    public void Traversal_StepLimit_GuardsInfiniteLoops()
    {
        // граф в 30 вершин-звёздочку не должен зациклить построение шагов
        var g = new GraphState();
        var center = g.AddNode("0", 0, 0).Id;
        foreach (int i in Enumerable.Range(1, 29))
        {
            var v = g.AddNode(i.ToString(), 10 * i, 10 * i).Id;
            g.AddEdge(center, v, i);
        }
        var steps = Traversal.BuildBfsSteps(g, center);
        Assert.Equal("done", steps[^1].Kind);
        Assert.Equal(30, steps[^1].Order.Count);
    }

    [Fact]
    public void Traversal_EmptyGraph_IsReported()
    {
        var g = new GraphState();
        var ex = Assert.Throws<GraphFormatException>(() => Traversal.BuildBfsSteps(g, 1));
        Assert.Contains("Граф пуст", ex.Message);
        Assert.Throws<GraphFormatException>(() => Traversal.BuildDfsSteps(g, 1));
    }

    [Fact]
    public void Traversal_UnknownStart_IsReported()
    {
        var (g, ids) = CityGraph();
        var ex = Assert.Throws<GraphFormatException>(() => Traversal.BuildBfsSteps(g, 9999));
        Assert.Contains("Стартовая вершина не найдена", ex.Message);
        Assert.Throws<GraphFormatException>(() => Traversal.BuildDfsSteps(g, 9999));
    }

    [Fact]
    public void Bfs_SkipSteps_MentionEdgeWeight()
    {
        var (g, ids) = CityGraph();
        var steps = Traversal.BuildBfsSteps(g, ids["A"]);
        var skip = steps.Where(s => s.Kind == "skip").ToList();
        Assert.NotEmpty(skip);
        Assert.All(skip, s => Assert.Equal("skip", s.EdgeKind));
        Assert.Contains(skip, s => s.Text.Contains("уже посещён"));
    }
}
