using LabApp.Core.Graphs;
using Xunit;

namespace LabApp.Tests;

/// <summary>Задание 4: пошаговый поиск кратчайшего пути между двумя вершинами (Дейкстра) —
/// контрольные расстояния и маршрут, порядок фиксации вершин, отказ рёбер «не лучше»,
/// остановка при достижении цели, ориентированный граф, недостижимая цель, снимки шагов.</summary>
public class ShortestPathTests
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

    /// <summary>Несвязный граф из пресета «two-components»: A–B3, A–D4, B–C5, C–D2 и X–Y6, Y–Z3.</summary>
    private static (GraphState G, Dictionary<string, int> Ids) TwoComponents()
    {
        var g = new GraphState();
        var ids = new Dictionary<string, int>();
        foreach (var name in new[] { "A", "B", "C", "D", "X", "Y", "Z" })
            ids[name] = g.AddNode(name, 100 + 80 * ids.Count, 300).Id;
        foreach (var (a, b, w) in new (string, string, int)[]
                 { ("A","B",3), ("A","D",4), ("B","C",5), ("C","D",2), ("X","Y",6), ("Y","Z",3) })
            g.AddEdge(ids[a], ids[b], w);
        return (g, ids);
    }

    private static string PathText(GraphState g, IReadOnlyList<int> pathNodes) =>
        string.Join("→", pathNodes.Select(id => g.NodeById(id)!.Name));

    private static int WeightOf(GraphState g, int edgeId) => g.EdgeById(edgeId)!.W;

    [Fact]
    public void CityGraph_AtoF_FindsPathThroughCheapEdges()
    {
        var (g, ids) = CityGraph();
        var steps = ShortestPath.BuildSteps(g, ids["A"], ids["F"]);
        var final = steps[^1];
        Assert.Equal("done", final.Kind);
        // кратчайший путь A→F: A—C (2) + C—E (4) + E—F (6) = 12, а не A—B—…—F (17) и не через D
        Assert.Equal("A→C→E→F", PathText(g, final.PathNodes));
        Assert.Equal(3, final.PathEdges.Count);
        Assert.Equal(12, final.TotalCost);
        Assert.Equal(12, final.PathEdges.Sum(e => WeightOf(g, e)));
        // к моменту финиша цель зафиксирована
        Assert.Contains(ids["F"], final.Settled);
        Assert.Equal(final.PathNodes[^1], final.Settled[^1]); // цель — последняя зафиксированная
    }

    [Fact]
    public void CityGraph_DistancesMatchIndependentComputation()
    {
        var (g, ids) = CityGraph();
        var final = ShortestPath.BuildSteps(g, ids["A"], ids["F"])[^1];
        var dist = final.Dists.ToDictionary(d => d.NodeId, d => d.Dist);
        Assert.Equal(0, dist[ids["A"]]);
        Assert.Equal(2, dist[ids["C"]]);
        Assert.Equal(4, dist[ids["B"]]);
        Assert.Equal(6, dist[ids["E"]]);
        Assert.Equal(9, dist[ids["D"]]);   // A—B—D = 9 = A—C—E—D; дешевле не нашлось
        Assert.Equal(12, dist[ids["F"]]);
    }

    [Fact]
    public void Stops_RightAfterTargetIsSettled()
    {
        var (g, ids) = CityGraph();
        var steps = ShortestPath.BuildSteps(g, ids["A"], ids["C"]);
        var final = steps[^1];
        Assert.Equal("done", final.Kind);
        Assert.Equal("A→C", PathText(g, final.PathNodes));
        Assert.Equal(2, final.TotalCost);
        // цель зафиксирована второй — остальные вершины остаются необработанными
        Assert.Equal(new[] { ids["A"], ids["C"] }, final.Settled);
        // дерево путей накрывает и «запасной» маршрут к B, и путь к цели
        Assert.Equal(2, final.TreeEdges.Count);
    }

    [Fact]
    public void SettleOrder_TakesCheapestKnownVertexFirst()
    {
        var (g, ids) = CityGraph();
        var steps = ShortestPath.BuildSteps(g, ids["A"], ids["F"]);
        // порядок фиксации: A(0), C(2), B(4), E(6), D(9), F(12)
        var settledOrder = steps[^1].Settled;
        Assert.Equal(new[] { "A", "C", "B", "E", "D", "F" }, settledOrder.Select(id => g.NodeById(id)!.Name));
        // каждая фиксация — отдельный шаг с текстом про ближайшую вершину
        int settles = steps.Count(s => s.Kind == "settle");
        Assert.Equal(6, settles);
    }

    [Fact]
    public void ExpensiveEdge_SkippedAsNotBetter()
    {
        var (g, ids) = CityGraph();
        var steps = ShortestPath.BuildSteps(g, ids["A"], ids["F"]);
        // ребро B—E (7): расстояние через B — 4 + 7 = 11 — хуже уже известного 6 (через C)
        var skips = steps.Where(s => s.Kind == "skip").ToList();
        Assert.Contains(skips, s => s.Text.Contains("B—E") && s.Text.Contains("11") && s.Text.Contains("6"));
        // отказ попадает в снимок и остаётся в нём до конца
        var final = steps[^1];
        int be = g.Edges.First(e => (e.From == ids["B"] && e.To == ids["E"]) || (e.From == ids["E"] && e.To == ids["B"])).Id;
        Assert.Contains(be, final.Skipped);
        // отброшенное ребро не входит ни в дерево путей, ни в итоговый маршрут
        Assert.DoesNotContain(be, final.TreeEdges);
        Assert.DoesNotContain(be, final.PathEdges);
    }

    [Fact]
    public void PathSnapshot_ShowsCurrentBestRouteToTarget()
    {
        var (g, ids) = CityGraph();
        var steps = ShortestPath.BuildSteps(g, ids["A"], ids["F"]);
        // пока цель не имеет известного расстояния — путь пуст
        Assert.All(steps.TakeWhile(s => s.TotalCost == null), s => Assert.Empty(s.PathNodes));
        // как только расстояние до F появляется (шаг с релаксацией E—F), путь уже показан
        var firstWithPath = steps.First(s => s.PathNodes.Count > 0);
        Assert.Equal("A→C→E→F", PathText(g, firstWithPath.PathNodes));
        Assert.Equal(12, firstWithPath.TotalCost);
        // итоговый путь совпадает с первым найденным: улучшений не потребовалось
        Assert.Equal(steps[^1].PathNodes, firstWithPath.PathNodes);
    }

    [Fact]
    public void Steps_DistancesNeverIncrease_AndAreSorted()
    {
        var (g, ids) = CityGraph();
        var steps = ShortestPath.BuildSteps(g, ids["A"], ids["F"]);
        var best = new Dictionary<int, int>();
        foreach (var s in steps)
        {
            // снимок расстояний идёт по возрастанию
            var ds = s.Dists.Select(d => d.Dist).ToList();
            Assert.Equal(ds.OrderBy(x => x).ToList(), ds);
            foreach (var d in s.Dists)
            {
                // расстояние известной вершины только уменьшается
                if (best.TryGetValue(d.NodeId, out int prev))
                    Assert.True(d.Dist <= prev, $"расстояние до {d.NodeId} выросло: {prev} → {d.Dist}");
                best[d.NodeId] = d.Dist;
            }
            // зафиксированные вершины не теряются
            Assert.Equal(s.Settled.Count, s.Settled.Distinct().Count());
        }
    }

    [Fact]
    public void Steps_PrevsAndTreeEdges_Agree()
    {
        var (g, ids) = CityGraph();
        foreach (var steps in new[] { ShortestPath.BuildSteps(g, ids["A"], ids["F"]), ShortestPath.BuildSteps(g, ids["B"], ids["D"]) })
        {
            foreach (var s in steps)
            {
                // у каждой известной вершины с «предыдущей» есть ровно одно ребро дерева,
                // и оно соединяет её с этой предыдущей
                var withPrev = s.Prevs.Where(p => p.PrevId != null).ToList();
                Assert.Equal(withPrev.Count, s.TreeEdges.Count);
                foreach (var p in withPrev)
                {
                    Assert.Contains(s.TreeEdges, id =>
                    {
                        var e = g.EdgeById(id)!;
                        return (e.From == p.NodeId && e.To == p.PrevId) || (e.To == p.NodeId && e.From == p.PrevId);
                    });
                }
            }
        }
    }

    [Fact]
    public void DirectedGraph_PathFollowsArrows()
    {
        var g = new GraphState { Directed = true };
        var s = g.AddNode("S", 0, 0).Id;
        var a = g.AddNode("A", 10, 10).Id;
        var b = g.AddNode("B", 20, 20).Id;
        g.AddEdge(s, a, 5);
        g.AddEdge(b, a, 3); // стрелка идёт В A — из S в B по ней пройти нельзя

        // из S в B пути нет: единственная стрелка из S ведёт в A
        var noPath = ShortestPath.BuildSteps(g, s, b);
        Assert.Equal("unreachable", noPath[^1].Kind);
        Assert.Empty(noPath[^1].PathNodes);
        Assert.Null(noPath[^1].TotalCost);
        Assert.Contains("Пути из", noPath[^1].Text);

        // в обратную сторону путь есть: B→A (3), встречное ребро S→A в нём не участвует
        var ba = ShortestPath.BuildSteps(g, b, a);
        Assert.Equal("done", ba[^1].Kind);
        Assert.Equal("B→A", PathText(g, ba[^1].PathNodes));
        Assert.Equal(3, ba[^1].TotalCost);
        // в тексте шагов названы старт и цель
        Assert.Contains("Старт — вершина B", ba[0].Text);
        Assert.Contains("цель — вершина A", ba[0].Text);
    }

    [Fact]
    public void UndirectedGraph_UsesEdgesInBothDirections()
    {
        var g = new GraphState { Directed = false };
        var a = g.AddNode("A", 0, 0).Id;
        var b = g.AddNode("B", 10, 10).Id;
        g.AddEdge(a, b, 7); // хранится как A—B, но работает в обе стороны
        var steps = ShortestPath.BuildSteps(g, b, a);
        Assert.Equal("done", steps[^1].Kind);
        Assert.Equal("B→A", PathText(g, steps[^1].PathNodes));
        Assert.Equal(7, steps[^1].TotalCost);
    }

    [Fact]
    public void DisconnectedGraph_TargetInOtherComponent_IsUnreachable()
    {
        var (g, ids) = TwoComponents();
        var steps = ShortestPath.BuildSteps(g, ids["A"], ids["X"]);
        var final = steps[^1];
        Assert.Equal("unreachable", final.Kind);
        Assert.Empty(final.PathNodes);
        Assert.Null(final.TotalCost);
        Assert.Contains("разных компонентах", final.Text);
        // обошли всю первую компоненту и остановились
        Assert.Equal(new[] { "A", "B", "D", "C" }, final.Settled.Select(id => g.NodeById(id)!.Name));
    }

    [Fact]
    public void StartStep_ExplainsGoalAndZeroDistance()
    {
        var (g, ids) = CityGraph();
        var steps = ShortestPath.BuildSteps(g, ids["B"], ids["D"]);
        Assert.Equal("start", steps[0].Kind);
        Assert.Contains("Старт — вершина B", steps[0].Text);
        Assert.Contains("цель — вершина D", steps[0].Text);
        Assert.Contains("0", steps[0].Text);
        Assert.Single(steps[0].Dists); // известен только старт
        Assert.Equal(0, steps[0].Dists[0].Dist);
    }

    [Fact]
    public void SameStartAndTarget_IsReported()
    {
        var (g, ids) = CityGraph();
        var ex = Assert.Throws<GraphFormatException>(() => ShortestPath.BuildSteps(g, ids["A"], ids["A"]));
        Assert.Contains("совпадают", ex.Message);
    }

    [Fact]
    public void EmptyGraph_IsReported()
    {
        var g = new GraphState();
        Assert.Contains("Граф пуст", Assert.Throws<GraphFormatException>(() => ShortestPath.BuildSteps(g, 1, 2)).Message);
    }

    [Fact]
    public void UnknownVertex_IsReported()
    {
        var (g, ids) = CityGraph();
        Assert.Contains("не найдена",
            Assert.Throws<GraphFormatException>(() => ShortestPath.BuildSteps(g, ids["A"], 9999)).Message);
        Assert.Contains("не найдена",
            Assert.Throws<GraphFormatException>(() => ShortestPath.BuildSteps(g, 9999, ids["A"])).Message);
    }

    [Fact]
    public void SingleNodeGraph_SameVertexOnly_IsReported()
    {
        var g = new GraphState();
        var a = g.AddNode("A", 0, 0).Id;
        // единственная вершина — «куда» совпадает с «откуда», другого варианта нет
        Assert.Contains("совпадают", Assert.Throws<GraphFormatException>(() => ShortestPath.BuildSteps(g, a, a)).Message);
    }
}
