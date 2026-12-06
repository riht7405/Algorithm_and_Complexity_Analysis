using LabApp.Core.Graphs;
using LabApp.Core.Networks;
using Xunit;

namespace LabApp.Tests;

/// <summary>Задание 2: пошаговая трассировка алгоритма Эдмондса–Карпа — контрольные
/// значения максимального потока, корректность потока, минимальный разрез и тексты шагов.</summary>
public class MaxFlowTests
{
    private static NetworkState FromMatrix(string csv)
    {
        var (net, errors, _) = NetworkFileIO.BuildFromMatrixText(csv);
        Assert.True(net != null, "матрица не разобрана: " + string.Join("; ", errors));
        return net!;
    }

    private const string ClassicCsv = """
        ;S;A;B;C;D;T
        S;0;16;13;0;0;0
        A;0;0;0;12;0;0
        B;0;4;0;0;14;0
        C;0;0;9;0;0;20
        D;0;0;0;7;0;4
        T;0;0;0;0;0;0
        """;

    private const string SmallCsv = """
        ;S;A;B;T
        S;0;3;2;0
        A;0;0;1;2
        B;0;0;0;3
        T;0;0;0;0
        """;

    private const string ParallelCsv = """
        ;S;A;B;T
        S;0;10;10;0
        A;0;0;3;7
        B;0;0;0;15
        T;0;0;0;0
        """;

    private const string CityCsv = """
        ;S;A;B;C;D;E;F;T
        S;0;10;5;15;0;0;0;0
        A;0;0;0;0;9;4;0;0
        B;0;0;0;0;4;8;0;0
        C;0;0;0;0;0;10;0;0
        D;0;0;0;0;0;0;10;0
        E;0;0;0;0;7;0;6;9
        F;0;0;0;0;0;0;0;12
        T;0;0;0;0;0;0;0;0
        """;

    // ---------- контрольные значения (проверены независимой реализацией на Python) ----------

    [Theory]
    [InlineData(ClassicFlow)]  // классическая сеть из CLRS
    [InlineData(SmallFlow)]    // малая сеть
    [InlineData(ParallelFlow)] // два параллельных маршрута
    [InlineData(CityFlow)]     // большая сеть на 8 узлов
    public void MaxFlow_KnownValues(int expected)
    {
        var net = expected switch
        {
            ClassicFlow => FromMatrix(ClassicCsv),
            SmallFlow => FromMatrix(SmallCsv),
            ParallelFlow => FromMatrix(ParallelCsv),
            _ => FromMatrix(CityCsv),
        };
        Assert.Equal(expected, MaxFlow.MaxFlowValue(net));
    }

    public const int ClassicFlow = 23;
    public const int SmallFlow = 5;
    public const int ParallelFlow = 20;
    public const int CityFlow = 21;

    [Fact]
    public void MaxFlow_ReverseEdgeNetwork_FindsThree()
    {
        // Сеть, в которой часть потока «возвращается» обратным остаточным ребром.
        var csv = """
            ;S;A;C;B;T
            S;0;2;2;0;0
            A;0;0;0;2;1
            C;0;0;0;2;0
            B;0;0;0;0;2
            T;0;0;0;0;0
            """;
        Assert.Equal(3, MaxFlow.MaxFlowValue(FromMatrix(csv)));
    }

    // ---------- корректность потока в трассировке ----------

    [Fact]
    public void Steps_FlowIsFeasibleAndConserves()
    {
        var net = FromMatrix(ClassicCsv);
        var steps = MaxFlow.BuildSteps(net);
        var g = net.Graph;

        foreach (var step in steps)
        {
            // Поток не превышает пропускную способность и не отрицателен.
            foreach (var e in g.Edges)
            {
                int f = step.Flows.First(x => x.EdgeId == e.Id).Flow;
                Assert.InRange(f, 0, e.W);
            }
            // Сохранение потока: для всех узлов, кроме истока и стока, приток равен оттоку
            // (когда поток уже пущен и путь не «висит в воздухе» — проверяем на каждом шаге).
            foreach (var n in g.Nodes)
            {
                if (n.Id == net.SourceId || n.Id == net.SinkId) continue;
                int inFlow = g.Edges.Where(e => e.To == n.Id).Sum(e => step.Flows.First(x => x.EdgeId == e.Id).Flow);
                int outFlow = g.Edges.Where(e => e.From == n.Id).Sum(e => step.Flows.First(x => x.EdgeId == e.Id).Flow);
                Assert.Equal(inFlow, outFlow);
            }
            // Величина потока = приток в сток.
            int intoSink = g.Edges.Where(e => e.To == net.SinkId).Sum(e => step.Flows.First(x => x.EdgeId == e.Id).Flow);
            Assert.Equal(step.FlowValue, intoSink);
        }
    }

    [Fact]
    public void Steps_LastIsDone_AndFlowGrowsMonotonically()
    {
        var net = FromMatrix(CityCsv);
        var steps = MaxFlow.BuildSteps(net);
        Assert.Equal("done", steps[^1].Kind);
        Assert.Equal(21, steps[^1].FlowValue);
        Assert.Contains("21", steps[^1].Text);

        int previous = 0;
        foreach (var step in steps.Where(s => s.Kind == "augment"))
        {
            Assert.True(step.FlowValue > previous, "поток должен расти с каждым увеличением");
            previous = step.FlowValue;
        }
        Assert.True(previous > 0);
    }

    [Fact]
    public void CutStep_SumOfCutCapacities_EqualsFlowValue()
    {
        var net = FromMatrix(CityCsv);
        var steps = MaxFlow.BuildSteps(net);
        var cutStep = steps.First(s => s.Kind == "cut");
        Assert.NotEmpty(cutStep.CutEdges);
        int cutSum = cutStep.CutEdges
            .Sum(id => net.Graph.EdgeById(id)!.W);
        Assert.Equal(21, cutSum);
        // Все рёбра разреза насыщены (после трассировки поток на них равен пропускной способности).
        var lastStep = steps[^1];
        foreach (int id in cutStep.CutEdges)
            Assert.Equal(net.Graph.EdgeById(id)!.W, lastStep.Flows.First(f => f.EdgeId == id).Flow);
    }

    [Fact]
    public void PathFoundStep_ListsPathAndBottleneck()
    {
        var net = FromMatrix(SmallCsv);
        var steps = MaxFlow.BuildSteps(net);
        var found = steps.First(s => s.Kind == "path-found");
        Assert.NotEmpty(found.Path);
        // Первый шаг пути выходит из истока, последний — входит в сток.
        var firstEdge = net.Graph.EdgeById(found.Path[0].EdgeId)!;
        Assert.Equal(net.SourceId, firstEdge.From);
        var lastEdge = net.Graph.EdgeById(found.Path[^1].EdgeId)!;
        Assert.Equal(net.SinkId, lastEdge.To);
        Assert.Contains("Узкое место", found.Text);
    }

    [Fact]
    public void Steps_ExplainSaturatedEdgesDuringBfs()
    {
        // В сети CLRS уже после первой фазы появляется насыщенное ребро —
        // BFS должен объяснять такие рёбра в тексте шагов.
        var net = FromMatrix(ClassicCsv);
        var steps = MaxFlow.BuildSteps(net);
        Assert.Contains(steps, s => s.Kind == "bfs-skip" && s.Text.Contains("перегружено"));
        Assert.Contains(steps, s => s.Kind == "bfs-visit" && s.Text.Contains("остаточная пропускная способность"));
    }

    [Fact]
    public void UnreachableSink_FlowIsZero()
    {
        // Сток существует, но не достижим из истока.
        var net = new NetworkState();
        int s = net.AddNode("S", 100, 300).Id;
        int a = net.AddNode("A", 450, 300).Id;
        int t = net.AddNode("T", 800, 300).Id;
        net.AddEdge(s, a, 5); // в сток из A дороги нет
        net.SetSource(s);
        net.SetSink(t);
        var steps = MaxFlow.BuildSteps(net);
        Assert.Equal("done", steps[^1].Kind);
        Assert.Equal(0, steps[^1].FlowValue);
        Assert.Contains(steps, s => s.Kind == "blocked");
    }

    // ---------- полный снимок состояния ----------

    [Fact]
    public void Steps_CarryFullSnapshots()
    {
        var net = FromMatrix(SmallCsv);
        var steps = MaxFlow.BuildSteps(net);
        foreach (var step in steps)
        {
            // В каждом снимке — поток по всем рёбрам сети.
            Assert.Equal(net.Graph.Edges.Count, step.Flows.Count);
        }
        // Снимки пути: у path-found и augment путь совпадает.
        var found = steps.First(s => s.Kind == "path-found");
        var augmented = steps.First(s => s.Kind == "augment");
        Assert.Equal(found.Path, augmented.Path);
    }

    // ---------- ошибки запуска ----------

    [Fact]
    public void SingleNode_IsRejected()
    {
        var net = new NetworkState();
        net.AddNode("S", 100, 300);
        var ex = Assert.Throws<GraphFormatException>(() => MaxFlow.BuildSteps(net));
        Assert.Contains("минимум 2 вершины", ex.Message);
    }

    [Fact]
    public void SourceEqualsSink_IsRejected()
    {
        var net = new NetworkState();
        int s = net.AddNode("S", 100, 300).Id;
        net.AddNode("T", 800, 300);
        net.SinkId = s; // искусственно ломаем состояние
        var ex = Assert.Throws<GraphFormatException>(() => MaxFlow.BuildSteps(net));
        Assert.Contains("совпадают", ex.Message);
    }
}
