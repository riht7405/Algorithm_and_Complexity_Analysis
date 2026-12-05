using LabApp.Core.Graphs;
using Xunit;

namespace LabApp.Tests;

/// <summary>Задание 1: разбор и проверка матриц смежности и инцидентности —
/// корректные таблицы собираются в граф, некорректные получают точные ошибки.</summary>
public class GraphMatrixIOTests
{
    private static string[] Errors(MatrixParseResult res) => res.Errors.ToArray();

    // ---------- матрица смежности ----------

    [Fact]
    public void Adjacency_SymmetricMatrix_BuildsUndirectedGraph()
    {
        var res = GraphMatrixIO.ParseMatrixInput("  A B C\nA 0 4 2\nB 4 0 0\nC 2 0 0", "adj");
        Assert.True(res.Ok);
        Assert.False(res.Directed);
        Assert.Equal(["A", "B", "C"], res.Names);
        Assert.Equal(2, res.Edges.Count);
        Assert.Equal((0, 1, 4), (res.Edges[0].From, res.Edges[0].To, res.Edges[0].W));
        Assert.Equal((0, 2, 2), (res.Edges[1].From, res.Edges[1].To, res.Edges[1].W));
    }

    [Fact]
    public void Adjacency_AsymmetricMatrix_BuildsDirectedGraphWithWarning()
    {
        var res = GraphMatrixIO.ParseMatrixInput("A B\n0 2\n0 0", "adj");
        Assert.True(res.Ok);
        Assert.True(res.Directed);
        Assert.Contains(res.Warnings, w => w.Contains("несимметрична"));
        Assert.Single(res.Edges);
    }

    [Fact]
    public void Adjacency_SingleCellMatrix_IsUndirected()
    {
        var res = GraphMatrixIO.ParseMatrixInput("A\n0", "adj");
        Assert.True(res.Ok);
        Assert.False(res.Directed); // у одной вершины «несимметричность» не определяется
        Assert.Empty(res.Edges);
    }

    [Fact]
    public void Adjacency_DiagonalLoop_IsReported()
    {
        var res = GraphMatrixIO.ParseMatrixInput("A B\n2 0\n0 0", "adj");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("петля") && e.Contains("A"));
    }

    [Theory]
    [InlineData("-3", "отрицательным")]
    [InlineData("1000", "максимум 999")]
    [InlineData("abc", "ожидалось целое число")]
    public void Adjacency_BadCellValues_AreReported(string cell, string errorPart)
    {
        var res = GraphMatrixIO.ParseMatrixInput($"A B\n0 {cell}\n0 0", "adj");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains(errorPart));
    }

    [Fact]
    public void Adjacency_RaggedRows_AreReported()
    {
        var res = GraphMatrixIO.ParseMatrixInput("A B\n0 4\n1", "adj");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("Строка 2") && e.Contains("найдено 1"));
    }

    [Fact]
    public void Adjacency_NonSquare_IsReported()
    {
        var res = GraphMatrixIO.ParseMatrixInput("A B C\n0 4 0\n4 0 0", "adj");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("квадратной") && e.Contains("строк 2"));
    }

    [Fact]
    public void Adjacency_EmptyInput_IsReported()
    {
        Assert.False(GraphMatrixIO.ParseMatrixInput("   ", "adj").Ok);
        Assert.False(GraphMatrixIO.ParseMatrixInput("", "adj").Ok);
    }

    [Fact]
    public void Adjacency_HeaderCountMismatch_IsReported()
    {
        var res = GraphMatrixIO.ParseMatrixInput("A B C\n0 4\n4 0", "adj");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("Заголовок: 3 меток"));
    }

    [Fact]
    public void Adjacency_DuplicateLabels_AreReported()
    {
        var res = GraphMatrixIO.ParseMatrixInput("A A\n0 4\n4 0", "adj");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("больше одного раза"));
    }

    [Fact]
    public void Adjacency_TooManyVertices_IsReported()
    {
        var names = Enumerable.Range(1, 31).Select(i => "v" + i);
        var header = string.Join(' ', names);
        var rows = string.Join("\n", Enumerable.Range(1, 31).Select(i => "v" + i + " " + string.Join(' ', Enumerable.Repeat(0, 31))));
        var res = GraphMatrixIO.ParseMatrixInput(header + "\n" + rows, "adj");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("Слишком много вершин: 31"));
    }

    [Fact]
    public void Adjacency_CommaAndSemicolonSeparators_Accepted()
    {
        // разные разделители в разных строках — каждый из них допустим
        var res = GraphMatrixIO.ParseMatrixInput("A B C\n0,4,2\n4;0;0\n2 0 0", "adj");
        Assert.True(res.Ok);
        Assert.Equal(2, res.Edges.Count);
    }

    [Fact]
    public void Adjacency_MixedFirstColumn_IsReported()
    {
        var res = GraphMatrixIO.ParseMatrixInput("1 B\n0 4\nA 0", "adj");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("Первый столбец"));
    }

    [Fact]
    public void Adjacency_TypographicMinusAndNbsp_AreNormalized()
    {
        // вставка из Word: неразрывный пробел и «типографский» минус
        var res = GraphMatrixIO.ParseMatrixInput("\u00A0A\u00A0B\n0\u00A04\n\u22123\u00A00", "adj");
        Assert.False(res.Ok); // минус-три — ошибка веса, но число распознано
        Assert.Contains(Errors(res), e => e.Contains("отрицательным"));
    }

    // ---------- матрица инцидентности ----------

    [Fact]
    public void Incidence_Undirected_BuildsGraphWithWeightWarning()
    {
        var res = GraphMatrixIO.ParseMatrixInput("  e1 e2\nA 1 0\nB 1 1\nC 0 1", "inc");
        Assert.True(res.Ok);
        Assert.False(res.Directed);
        Assert.Contains("вес 1", res.Warnings.First());
        Assert.Equal(2, res.Edges.Count);
        Assert.Equal((0, 1, 1), (res.Edges[0].From, res.Edges[0].To, res.Edges[0].W));
    }

    [Fact]
    public void Incidence_OrientedColumn_MakesGraphDirected()
    {
        var res = GraphMatrixIO.ParseMatrixInput("  e1 e2\nS 1 0\nA -1 1\nB 0 -1", "inc");
        Assert.True(res.Ok);
        Assert.True(res.Directed);
        Assert.Equal((0, 1), (res.Edges[0].From, res.Edges[0].To)); // S → A
        Assert.Equal((1, 2), (res.Edges[1].From, res.Edges[1].To)); // A → B
    }

    [Fact]
    public void Incidence_MixedColumns_AreRejected()
    {
        // в ориентированной матрице столбец с двумя «1» — ошибка
        var res = GraphMatrixIO.ParseMatrixInput("  e1 e2\nS 1 0\nA -1 1\nB 0 1", "inc");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("Столбец e2") && e.Contains("ровно одна «1»"));
    }

    [Fact]
    public void Incidence_UndirectedColumnWithOneOne_IsRejected()
    {
        var res = GraphMatrixIO.ParseMatrixInput("  e1\nA 1\nB 0\nC 0", "inc");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("Столбец e1") && e.Contains("ровно две «1» (концы ребра)"));
    }

    [Fact]
    public void Incidence_AllZeroColumns_AreRejected()
    {
        // столбцы без «1» — не рёбра
        var res = GraphMatrixIO.ParseMatrixInput("  e1 e2\nA 0 0\nB 0 0", "inc");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("Столбец e1") && e.Contains("ровно две «1»"));
        Assert.Contains(Errors(res), e => e.Contains("Столбец e2") && e.Contains("ровно две «1»"));
    }

    [Fact]
    public void Incidence_RowCountMismatch_IsReported()
    {
        // заголовок из двух вершин, а строка данных одна — неясно, где вершины
        var res = GraphMatrixIO.ParseMatrixInput("A B\n0 0", "inc");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("Число строк (1) не совпадает с числом вершин (2)"));
    }

    [Fact]
    public void Incidence_DuplicateEdge_IsRejected()
    {
        // два одинаковых столбца — кратное ребро
        var res = GraphMatrixIO.ParseMatrixInput("  e1 e2\nA 1 1\nB 1 1\nC 0 0", "inc");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("Столбец e2") && e.Contains("кратные рёбра"));
    }

    [Fact]
    public void Incidence_BadValue_IsRejected()
    {
        var res = GraphMatrixIO.ParseMatrixInput("  e1\nA 2\nB 1", "inc");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("допустимы только 1, −1 и 0"));
    }

    [Fact]
    public void Incidence_SingleVertex_IsRejected()
    {
        var res = GraphMatrixIO.ParseMatrixInput("  e1\nA 1", "inc");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("минимум 2 вершины"));
    }

    [Fact]
    public void Incidence_EmptyColumnsAfterWidthCheck_AreRejected()
    {
        // числовой столбец один, но он весь нулевой — рёбер нет
        var res = GraphMatrixIO.ParseMatrixInput("  e1\nA 0\nB 0", "inc");
        Assert.False(res.Ok);
        Assert.Contains(Errors(res), e => e.Contains("Столбец e1"));
    }

    // ---------- построение матриц из модели ----------

    [Fact]
    public void BuildAdjacency_MatchesEdges()
    {
        var g = ParseOk("  A B C\nA 0 4 2\nB 4 0 0\nC 2 0 0", "adj");
        var m = GraphMatrixIO.BuildAdjacency(g);
        Assert.Equal(["A", "B", "C"], m.Rows);
        Assert.Equal(4, m.Data[0][1]);
        Assert.Equal(4, m.Data[1][0]); // симметрия для неориентированного
        Assert.Equal(0, m.Data[1][2]);
    }

    [Fact]
    public void BuildIncidence_DirectedUsesMinusOne()
    {
        var g = ParseOk("  e1 e2\nS 1 0\nA -1 1\nB 0 -1", "inc");
        var m = GraphMatrixIO.BuildIncidence(g);
        Assert.Equal(["S", "A", "B"], m.Rows);
        Assert.Equal(["e1", "e2"], m.Cols);
        Assert.Equal(1, m.Data[0][0]);   // S — исток e1
        Assert.Equal(-1, m.Data[1][0]);  // A — сток e1
        Assert.Contains("e1 = S→A (1)", m.Legend);
    }

    [Fact]
    public void BuildIncidence_UndirectedUsesTwoOnes()
    {
        var g = ParseOk("  e1 e2\nA 1 0\nB 1 1\nC 0 1", "inc");
        var m = GraphMatrixIO.BuildIncidence(g);
        Assert.Contains("e1 = A–B (1)", m.Legend);
        Assert.Equal(1, m.Data[0][0]);
        Assert.Equal(1, m.Data[1][0]);
    }

    // ---------- текст матрицы и CSV ----------

    [Fact]
    public void MatrixText_RoundtripsThroughParser()
    {
        var g = ParseOk("  A B C\nA 0 4 2\nB 4 0 0\nC 2 0 0", "adj");
        string text = GraphMatrixIO.ToMatrixText(g);
        var res = GraphMatrixIO.ParseMatrixInput(text, "adj");
        Assert.True(res.Ok);
        Assert.Equal(g.Nodes.Select(n => n.Name), res.Names);
        Assert.Equal(g.Edges.Count, res.Edges.Count);
    }

    [Fact]
    public void MatrixText_QuotesNamesWithSpaces()
    {
        var g = new GraphState();
        g.AddNode("A B", 0, 0);
        string text = GraphMatrixIO.ToMatrixText(g);
        Assert.StartsWith("\"A B\"", text);
    }

    [Fact]
    public void AdjCsv_RoundtripsThroughParser()
    {
        var g = ParseOk("  A B C\nA 0 4 2\nB 4 0 0\nC 2 0 0", "adj");
        string csv = GraphMatrixIO.ToAdjCsv(g);
        Assert.Contains(";", csv);
        var res = GraphMatrixIO.ParseMatrixInput(csv, "adj");
        Assert.True(res.Ok, string.Join(" | ", res.Errors));
        Assert.Equal(3, res.Names.Count);
        Assert.Equal(2, res.Edges.Count);
    }

    [Fact]
    public void IncCsv_ContainsEdgeColumns()
    {
        var g = ParseOk("  e1 e2\nA 1 0\nB 1 1\nC 0 1", "inc");
        string csv = GraphMatrixIO.ToIncCsv(g);
        Assert.Contains(";e1;e2", csv);
        Assert.Contains("A;1;0", csv);
    }

    // ---------- автоопределение типа ----------

    [Fact]
    public void DetectAndParse_PrefersAdjacency()
    {
        var (res, type) = GraphMatrixIO.DetectAndParse("  A B\nA 0 4\nB 4 0");
        Assert.Equal("adj", type);
        Assert.True(res.Ok);
    }

    [Fact]
    public void DetectAndParse_FallsBackToIncidence()
    {
        var (res, type) = GraphMatrixIO.DetectAndParse("  e1 e2\nA 1 0\nB 1 1\nC 0 1");
        Assert.Equal("inc", type);
        Assert.True(res.Ok);
    }

    [Fact]
    public void DetectAndParse_Garbage_ReturnsCombinedErrors()
    {
        var (res, _) = GraphMatrixIO.DetectAndParse("мама мыла раму");
        Assert.False(res.Ok);
        Assert.Contains(res.Errors, e => e.Contains("Как матрица смежности"));
        Assert.Contains(res.Errors, e => e.Contains("Как матрица инцидентности"));
    }

    // ---------- раскладка и сборка графа ----------

    [Fact]
    public void BuildGraph_PlacesNodesOnCircle()
    {
        var res = GraphMatrixIO.ParseMatrixInput("A B C D\n0 1 0 0\n1 0 1 0\n0 1 0 1\n0 0 1 0", "adj");
        var g = GraphMatrixIO.BuildGraph(res);
        Assert.Equal(4, g.Nodes.Count);
        // все вершины внутри поля канваса
        Assert.All(g.Nodes, n => { Assert.InRange(n.X, 45, 955); Assert.InRange(n.Y, 45, 575); });
    }

    private static GraphState ParseOk(string text, string type)
    {
        var res = GraphMatrixIO.ParseMatrixInput(text, type);
        Assert.True(res.Ok, string.Join(" | ", res.Errors));
        return GraphMatrixIO.BuildGraph(res);
    }
}
