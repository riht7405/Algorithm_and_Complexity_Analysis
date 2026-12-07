using LabApp.Core.Graphs;
using Xunit;

namespace LabApp.Tests;

/// <summary>Задание 3: пошаговое построение минимального остовного дерева алгоритмами
/// Прима и Краскала — жадный порядок рёбер, отказ рёбер-циклов, лес для несвязного
/// графа, снимки состояния и сохранение дерева в файл.</summary>
public class MstTests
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

    private static List<string> TreeNames(GraphState g, IReadOnlyList<int> treeEdges) =>
        treeEdges.Select(id =>
        {
            var e = g.EdgeById(id)!;
            return g.NodeById(e.From)!.Name + "—" + g.NodeById(e.To)!.Name + " " + e.W;
        }).ToList();

    private static int WeightOf(GraphState g, int edgeId) => g.EdgeById(edgeId)!.W;

    [Fact]
    public void Prim_CityGraph_BuildsSpanningTreeWithWeight19()
    {
        var (g, ids) = CityGraph();
        var steps = Mst.BuildPrimSteps(g, ids["A"]);
        var final = steps[^1];
        Assert.Equal("done", final.Kind);
        Assert.Equal(5, final.TreeEdges.Count);          // V − 1 ребро
        Assert.Equal(g.Nodes.Count, final.InTree.Count); // покрывает все вершины
        Assert.Equal(19, final.TotalWeight);             // 2 + 3 + 4 + 4 + 6
        Assert.Equal(19, final.TreeEdges.Sum(e => WeightOf(g, e)));
        // Самые дешёвые рёбра попали в дерево
        Assert.Contains(TreeNames(g, final.TreeEdges), nm => nm.StartsWith("A—C 2"));
        Assert.Contains(TreeNames(g, final.TreeEdges), nm => nm.StartsWith("D—E 3"));
        Assert.Contains(TreeNames(g, final.TreeEdges), nm => nm.StartsWith("E—F 6"));
    }

    [Fact]
    public void Kruskal_CityGraph_GivesSameTreeAsPrim()
    {
        var (g, ids) = CityGraph();
        var prim = Mst.BuildPrimSteps(g, ids["A"])[^1];
        var kruskal = Mst.BuildKruskalSteps(g)[^1];
        Assert.Equal("done", kruskal.Kind);
        Assert.Equal(prim.TotalWeight, kruskal.TotalWeight);
        // Оба алгоритма выбирают один и тот же набор рёбер
        Assert.Equal(prim.TreeEdges.OrderBy(x => x).ToList(), kruskal.TreeEdges.OrderBy(x => x).ToList());
    }

    [Fact]
    public void Prim_TakesCheapestCandidateFirst()
    {
        var (g, ids) = CityGraph();
        var steps = Mst.BuildPrimSteps(g, ids["A"]);
        // стартовых кандидатов два: A—B (4) и A—C (2) — первым берётся A—C, а не A—B
        Assert.Contains(steps, s => s.Kind == "start" && s.Text.Contains("A—B (4)") && s.Text.Contains("A—C (2)"));
        var accepts = steps.Where(s => s.Kind == "accept").ToList();
        Assert.Contains("A—C (вес 2)", accepts[0].Text);
        // при равном весе ребро, раньше добавленное в граф, идёт первым: A—B (4) раньше C—E (4)
        int idxAB = accepts.FindIndex(s => s.Text.Contains("A—B (вес 4)"));
        int idxCE = accepts.FindIndex(s => s.Text.Contains("C—E (вес 4)"));
        Assert.True(idxAB >= 0 && idxCE >= 0 && idxAB < idxCE);
    }

    [Fact]
    public void Kruskal_RejectsCycleEdges()
    {
        var (g, ids) = CityGraph();
        var steps = Mst.BuildKruskalSteps(g);
        var skips = steps.Where(s => s.Kind == "skip").ToList();
        Assert.Equal(3, skips.Count); // B—D, B—E, D—F дороже пути через дерево
        Assert.All(skips, s => Assert.Contains("цикл", s.Text));
        Assert.All(skips, s => Assert.Equal("skip", s.EdgeKind));
        var final = steps[^1];
        Assert.Contains(final.Rejected, id => g.EdgeById(id)!.W == 5);
        Assert.Contains(final.Rejected, id => g.EdgeById(id)!.W == 7);
        Assert.Contains(final.Rejected, id => g.EdgeById(id)!.W == 8);
    }

    [Fact]
    public void Prim_SkipsEdgesInsideTree()
    {
        var (g, ids) = CityGraph();
        var steps = Mst.BuildPrimSteps(g, ids["A"]);
        var skips = steps.Where(s => s.Kind == "skip").ToList();
        Assert.NotEmpty(skips);
        Assert.All(skips, s => Assert.Contains("цикл", s.Text));
        // после шага-отказа ребро исключено из кандидатов и попало в отброшенные
        foreach (var s in skips.Where(s => s.ActiveEdgeId != null))
        {
            Assert.DoesNotContain(s.ActiveEdgeId!.Value, s.Candidates);
            Assert.Contains(s.ActiveEdgeId!.Value, s.Rejected);
        }
    }

    [Fact]
    public void Steps_CandidatesAreSortedByWeight()
    {
        var (g, ids) = CityGraph();
        foreach (var steps in new[] { Mst.BuildPrimSteps(g, ids["A"]), Mst.BuildKruskalSteps(g) })
        {
            foreach (var s in steps)
            {
                var ws = s.Candidates.Select(e => WeightOf(g, e)).ToList();
                Assert.Equal(ws.OrderBy(x => x).ToList(), ws);
            }
        }
    }

    [Fact]
    public void Prim_CandidatesAlwaysTouchTheTree()
    {
        var (g, ids) = CityGraph();
        var steps = Mst.BuildPrimSteps(g, ids["A"]);
        // «Ленивая» очередь: ребро попадает в кандидаты, когда один его конец входит в дерево,
        // и лежит там до своего хода; устаревшее ребро (оба конца в дереве) отбрасывается
        // отдельным шагом. Значит у каждого кандидата хотя бы один конец — в дереве.
        foreach (var s in steps.Where(s => s.Kind != "done"))
        {
            var inTree = new HashSet<int>(s.InTree);
            foreach (var e in s.Candidates.Select(id => g.EdgeById(id)!))
                Assert.True(inTree.Contains(e.From) || inTree.Contains(e.To),
                    "ребро-кандидат должно касаться дерева хотя бы одним концом");
        }
    }

    [Fact]
    public void Prim_SkipsComeFromQueueInWeightOrder()
    {
        var (g, ids) = CityGraph();
        var steps = Mst.BuildPrimSteps(g, ids["A"]);
        Assert.Equal(10, steps.Count); // старт, 5 добавлений, 3 отказа, финиш
        // Отбрасывается только то, что ещё шаг назад лежало в очереди кандидатов,
        // а сам шаг-отказ ничего не меняет: ни вершин, ни рёбер, ни веса дерева.
        for (int i = 1; i < steps.Count; i++)
        {
            var s = steps[i];
            if (s.Kind != "skip") continue;
            Assert.Contains(s.ActiveEdgeId!.Value, steps[i - 1].Candidates);
            Assert.Equal(steps[i - 1].InTree, s.InTree);
            Assert.Equal(steps[i - 1].TreeEdges, s.TreeEdges);
            Assert.Equal(steps[i - 1].TotalWeight, s.TotalWeight);
        }
        // Жадный порядок строгий: дешёвое C—E (вес 4) добавляется в дерево раньше,
        // чем из очереди достают и отбрасывают дорогое B—E (вес 7).
        int idxCE = steps.FindIndex(s => s.Kind == "accept" && s.Text.Contains("C—E (вес 4)"));
        int idxBE = steps.FindIndex(s => s.Kind == "skip" && s.Text.Contains("B—E (вес 7)"));
        Assert.True(idxCE >= 0 && idxBE > idxCE,
            "ребро веса 7 не может разбираться раньше ребра веса 4");
    }

    [Fact]
    public void Steps_SnapshotsGrowMonotonically()
    {
        var (g, ids) = CityGraph();
        foreach (var steps in new[] { Mst.BuildPrimSteps(g, ids["A"]), Mst.BuildKruskalSteps(g) })
        {
            int prevTreeNodes = 0, prevTreeEdges = 0, prevTotal = 0;
            foreach (var s in steps)
            {
                Assert.True(s.InTree.Count >= prevTreeNodes, "дерево не должно терять вершины");
                Assert.True(s.TreeEdges.Count >= prevTreeEdges, "дерево не должно терять рёбра");
                Assert.True(s.TotalWeight >= prevTotal, "вес дерева не должен уменьшаться");
                Assert.Equal(s.TreeEdges.Count, s.TreeEdges.Distinct().Count());
                (prevTreeNodes, prevTreeEdges, prevTotal) = (s.InTree.Count, s.TreeEdges.Count, s.TotalWeight);
            }
        }
    }

    [Fact]
    public void Prim_DisconnectedGraph_BuildsForest()
    {
        var (g, ids) = TwoComponents();
        var steps = Mst.BuildPrimSteps(g, ids["A"]);
        Assert.Contains(steps, s => s.Kind == "restart" && s.Text.Contains("X"));
        var final = steps[^1];
        Assert.Equal("done", final.Kind);
        Assert.Contains("лес", final.Text);
        Assert.Equal(2, final.Phase);           // две компоненты — два дерева
        Assert.Equal(5, final.TreeEdges.Count); // (V−1) + (V−1)
        Assert.Equal(18, final.TotalWeight);    // (3+2+4) + (3+6)
    }

    [Fact]
    public void Kruskal_DisconnectedGraph_BuildsForest()
    {
        var (g, ids) = TwoComponents();
        var steps = Mst.BuildKruskalSteps(g);
        var final = steps[^1];
        Assert.Contains("лес", final.Text);
        Assert.Equal(5, final.TreeEdges.Count);
        Assert.Equal(18, final.TotalWeight);
        Assert.Contains("X—Y", string.Join(";", TreeNames(g, final.TreeEdges)));
    }

    [Fact]
    public void Prim_DirectedGraph_IgnoresArrows()
    {
        var g = new GraphState { Directed = true };
        var s = g.AddNode("S", 0, 0).Id;
        var a = g.AddNode("A", 10, 10).Id;
        var b = g.AddNode("B", 20, 20).Id;
        g.AddEdge(s, a, 5);
        g.AddEdge(b, a, 3); // стрелка идёт В A — для остовного дерева направление не важно
        var steps = Mst.BuildPrimSteps(g, s);
        Assert.Contains("игнорируются", steps[0].Text);
        var final = steps[^1];
        Assert.Equal(2, final.TreeEdges.Count);
        Assert.Equal(8, final.TotalWeight);
    }

    [Fact]
    public void Prim_SingleNode_TreeWithoutEdges()
    {
        var g = new GraphState();
        var a = g.AddNode("A", 0, 0).Id;
        var prim = Mst.BuildPrimSteps(g, a);
        Assert.Equal("done", prim[^1].Kind);
        Assert.Empty(prim[^1].TreeEdges);
        Assert.Equal(0, prim[^1].TotalWeight);
        var kruskal = Mst.BuildKruskalSteps(g);
        Assert.Equal("done", kruskal[^1].Kind);
        Assert.Empty(kruskal[^1].TreeEdges);
    }

    [Fact]
    public void Triangle_TakesTwoCheapestEdges()
    {
        var g = new GraphState();
        var a = g.AddNode("A", 0, 0).Id;
        var b = g.AddNode("B", 10, 0).Id;
        var c = g.AddNode("C", 0, 10).Id;
        g.AddEdge(a, b, 1);
        g.AddEdge(b, c, 2);
        g.AddEdge(a, c, 3);
        var final = Mst.BuildKruskalSteps(g)[^1];
        Assert.Equal(2, final.TreeEdges.Count);
        Assert.Equal(3, final.TotalWeight);
        Assert.Equal(new[] { 1, 2 }, final.TreeEdges.Select(e => WeightOf(g, e)).OrderBy(x => x).ToList());
    }

    [Fact]
    public void EmptyGraph_IsReported()
    {
        var g = new GraphState();
        Assert.Contains("Граф пуст", Assert.Throws<GraphFormatException>(() => Mst.BuildPrimSteps(g, 1)).Message);
        Assert.Contains("Граф пуст", Assert.Throws<GraphFormatException>(() => Mst.BuildKruskalSteps(g)).Message);
    }

    [Fact]
    public void UnknownStart_IsReported()
    {
        var (g, _) = CityGraph();
        Assert.Contains("Стартовая вершина не найдена",
            Assert.Throws<GraphFormatException>(() => Mst.BuildPrimSteps(g, 9999)).Message);
    }

    [Fact]
    public void BuildFinal_MatchesLastStep()
    {
        var (g, ids) = CityGraph();
        var (edgeIds, total) = Mst.BuildFinal(g, "prim", ids["A"]);
        var last = Mst.BuildPrimSteps(g, ids["A"])[^1];
        Assert.Equal(total, last.TotalWeight);
        Assert.Equal(last.TreeEdges, edgeIds);
        var (kIds, kTotal) = Mst.BuildFinal(g, "kruskal", 0);
        Assert.Equal(total, kTotal);
        Assert.Equal(last.TreeEdges.OrderBy(x => x), kIds.OrderBy(x => x));
    }

    // ---------- сохранение остовного дерева в файл ----------

    [Fact]
    public void TreeJson_RoundTrip_RestoresTreeAsGraph()
    {
        var (g, ids) = CityGraph();
        var (edgeIds, total) = Mst.BuildFinal(g, "prim", ids["A"]);
        string json = MstFileIO.ToTreeJson(g, edgeIds, total, "prim");
        Assert.Contains("lab5-mst", json);

        var res = GraphFileIO.Import("spanning-tree.json", json);
        Assert.True(res.Ok);
        Assert.Equal("json", res.Type);
        var tree = res.Graph!;
        Assert.False(tree.Directed);
        Assert.Equal(g.Nodes.Count, tree.Nodes.Count);
        Assert.Equal(edgeIds.Count, tree.Edges.Count);
        Assert.Equal(total, tree.Edges.Sum(e => e.W));
        // рёбра дерева совпадают с рёбрами исходного дерева (по именам и весам)
        var expected = TreeNames(g, edgeIds).OrderBy(x => x).ToList();
        var actual = tree.Edges.Select(e =>
            tree.NodeById(e.From)!.Name + "—" + tree.NodeById(e.To)!.Name + " " + e.W).OrderBy(x => x).ToList();
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TreeJson_ImportedViaGraphImport_IsAccepted()
    {
        var (g, ids) = CityGraph();
        var (edgeIds, total) = Mst.BuildFinal(g, "kruskal", 0);
        string json = MstFileIO.ToTreeJson(g, edgeIds, total, "kruskal");
        var res = GraphFileIO.Import("tree.json", json);
        Assert.True(res.Ok);
        Assert.Equal(5, res.Graph!.Edges.Count);
    }

    [Fact]
    public void TreeCsv_IsSymmetricAdjacencyOfTree()
    {
        var (g, ids) = CityGraph();
        var (edgeIds, _) = Mst.BuildFinal(g, "prim", ids["A"]);
        string csv = MstFileIO.ToTreeCsv(g, edgeIds);
        var lines = csv.Split('\n');
        Assert.Equal(g.Nodes.Count + 1, lines.Length);
        var header = lines[0].Split(';');
        Assert.Equal("", header[0]);        // первая клетка заголовка пустая — как в файлах-пресетах
        Assert.Equal("A", header[1]);
        var weights = new Dictionary<(int, int), int>();
        for (int i = 1; i < lines.Length; i++)
        {
            var cells = lines[i].Split(';');
            Assert.Equal(g.Nodes[i - 1].Name, cells[0]);
            for (int j = 1; j < cells.Length; j++)
            {
                int v = int.Parse(cells[j]);
                if (v > 0) weights[(i - 1, j - 1)] = v;
            }
        }
        Assert.Equal(10, weights.Count); // 5 рёбер × 2 симметричные клетки
        foreach (var ((a, b), w) in weights)
            Assert.Equal(w, weights[(b, a)]);
    }
}
