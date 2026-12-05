using LabApp.Core;
using LabApp.Core.Graphs;
using Xunit;

namespace LabApp.Tests;

/// <summary>Задание 1: сохранение и загрузка графа в файл — свой JSON-формат
/// «lab5-graph» с координатами и весами плюс CSV-матрицы с автоопределением.</summary>
public class GraphFileIOTests
{
    private static GraphState SampleGraph()
    {
        var g = new GraphState { Directed = true };
        var s = g.AddNode("S", 110, 310).Id;
        var a = g.AddNode("A", 320, 130).Id;
        var b = g.AddNode("B", 320, 490).Id;
        g.AddEdge(s, a, 2);
        g.AddEdge(s, b, 3);
        return g;
    }

    // ---------- JSON: экспорт ----------

    [Fact]
    public void ToJson_ContainsFormatLabelNodesAndEdges()
    {
        string json = GraphFileIO.ToJson(SampleGraph());
        Assert.Contains("\"format\": \"lab5-graph\"", json);
        Assert.Contains("\"directed\": true", json);
        Assert.Contains("\"name\": \"S\"", json);
        Assert.Contains("\"from\": 0", json);
        Assert.Contains("\"w\": 2", json);
    }

    [Fact]
    public void ToJson_RoundsCoordinates()
    {
        var g = new GraphState();
        g.AddNode("A", 50.6, 100.4); // внутри поля: обрезка не срабатывает, округление — да
        string json = GraphFileIO.ToJson(g);
        Assert.Contains("\"x\": 51", json);
        Assert.Contains("\"y\": 100", json);
    }

    // ---------- JSON: импорт ----------

    [Fact]
    public void FromJson_RoundtripsGraph()
    {
        var original = SampleGraph();
        string json = GraphFileIO.ToJson(original);
        var res = GraphFileIO.Import("graph.json", json);
        Assert.True(res.Ok, string.Join(" | ", res.Errors));
        Assert.Equal("json", res.Type);
        var restored = res.Graph!;
        Assert.True(restored.Directed);
        Assert.Equal(original.Nodes.Select(n => (n.Name, n.X, n.Y)), restored.Nodes.Select(n => (n.Name, n.X, n.Y)));
        Assert.Equal(original.Edges.Count, restored.Edges.Count);
        Assert.Equal(2, restored.Edges[0].W);
    }

    [Fact]
    public void FromJson_DefaultsMissingCoordinates()
    {
        var res = GraphFileIO.Import("graph.json",
            """{"format":"lab5-graph","directed":false,"nodes":[{"name":"A"},{"name":"B"}],"edges":[]}""");
        Assert.True(res.Ok);
        Assert.All(res.Graph!.Nodes, n => { Assert.InRange(n.X, 45, 955); Assert.InRange(n.Y, 45, 575); });
    }

    [Fact]
    public void FromJson_MissingFormatAndArrays_AreReported()
    {
        var res = GraphFileIO.Import("graph.json", "{}");
        Assert.False(res.Ok);
        Assert.Contains(res.Errors, e => e.Contains("format: lab5-graph"));
        Assert.Contains(res.Errors, e => e.Contains("массива вершин"));
        Assert.Contains(res.Errors, e => e.Contains("массива рёбер"));
    }

    [Fact]
    public void FromJson_EmptyNodesList_IsReported()
    {
        var res = GraphFileIO.Import("graph.json", """{"format":"lab5-graph","nodes":[],"edges":[]}""");
        Assert.False(res.Ok);
        Assert.Contains(res.Errors, e => e.Contains("массива вершин"));
    }

    [Fact]
    public void FromJson_BrokenJson_IsReported()
    {
        var res = GraphFileIO.Import("graph.json", "{ не json");
        Assert.False(res.Ok);
        Assert.NotEmpty(res.Errors);
    }

    [Fact]
    public void FromJson_NameProblems_AreReported()
    {
        var res = GraphFileIO.Import("graph.json",
            """{"format":"lab5-graph","nodes":[{"name":"A"},{"name":""}],"edges":[]}""");
        Assert.False(res.Ok);
        Assert.Contains(res.Errors, e => e.Contains("Вершина №2: отсутствует имя"));
    }

    [Fact]
    public void FromJson_DuplicateNames_AreReported()
    {
        var res = GraphFileIO.Import("graph.json",
            """{"format":"lab5-graph","nodes":[{"name":"A"},{"name":"A"}],"edges":[]}""");
        Assert.False(res.Ok);
        Assert.Contains(res.Errors, e => e.Contains("больше одного раза"));
    }

    [Fact]
    public void FromJson_EdgeOutOfRange_IsReported()
    {
        var res = GraphFileIO.Import("graph.json",
            """{"format":"lab5-graph","nodes":[{"name":"A"},{"name":"B"}],"edges":[{"from":0,"to":5,"w":1}]}""");
        Assert.False(res.Ok);
        Assert.Contains(res.Errors, e => e.Contains("Ребро №1") && e.Contains("номерами вершин"));
    }

    [Fact]
    public void FromJson_EdgeWithoutWeight_IsReported()
    {
        var res = GraphFileIO.Import("graph.json",
            """{"format":"lab5-graph","nodes":[{"name":"A"},{"name":"B"}],"edges":[{"from":0,"to":1}]}""");
        Assert.False(res.Ok);
        Assert.Contains(res.Errors, e => e.Contains("Ребро №1") && e.Contains("Вес ребра"));
    }

    [Fact]
    public void FromJson_LoopEdge_IsReported()
    {
        var res = GraphFileIO.Import("graph.json",
            """{"format":"lab5-graph","nodes":[{"name":"A"}],"edges":[{"from":0,"to":0,"w":1}]}""");
        Assert.False(res.Ok);
        Assert.Contains(res.Errors, e => e.Contains("Ребро №1") && e.Contains("Петля"));
    }

    // ---------- CSV/TXT: автоопределение ----------

    [Fact]
    public void Import_CsvAdjacency_IsDetected()
    {
        var res = GraphFileIO.Import("matrix.csv", "A B\n0 4\n4 0");
        Assert.True(res.Ok, string.Join(" | ", res.Errors));
        Assert.Equal("adj", res.Type);
        Assert.Single(res.Graph!.Edges);
    }

    [Fact]
    public void Import_CsvIncidence_IsDetected()
    {
        var res = GraphFileIO.Import("matrix.csv", "e1 e2\nA 1 0\nB 1 1\nC 0 1");
        Assert.True(res.Ok, string.Join(" | ", res.Errors));
        Assert.Equal("inc", res.Type);
        Assert.Contains("вес 1", res.Warnings.First());
    }

    [Fact]
    public void Import_GarbageCsv_ReturnsCombinedErrors()
    {
        var res = GraphFileIO.Import("matrix.csv", "привет мир");
        Assert.False(res.Ok);
        Assert.Contains(res.Errors, e => e.Contains("Как матрица смежности"));
        Assert.Contains(res.Errors, e => e.Contains("Как матрица инцидентности"));
    }

    // ---------- хранилище пресетов ----------

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "lab5-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Store_ListsCsvFilesWithTitles()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "city-graph.csv"), "A B\n0 1\n1 0");
            File.WriteAllText(Path.Combine(dir, "plain.txt"), "A B\n0 1\n1 0");
            File.WriteAllText(Path.Combine(dir, "presets.json"), """{"city-graph.csv": "Город-граф"}""");
            File.WriteAllText(Path.Combine(dir, "skip-me.json"), "{}");

            var store = new FileSystemGraphStore(dir);
            var list = store.ListGraphs();
            Assert.Equal(2, list.Count); // json-файлы в списке не участвуют
            var city = list.First(f => f.FileName == "city-graph.csv");
            Assert.Equal("Город-граф", city.Title);
            Assert.Equal("plain", list.First(f => f.FileName == "plain.txt").Title);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Store_ReadGraphFile_StripsBom()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "bom.csv"), "A B\n0 1\n1 0", new System.Text.UTF8Encoding(true));
            var store = new FileSystemGraphStore(dir);
            string text = store.ReadGraphFile("bom.csv");
            Assert.DoesNotContain('\uFEFF', text);
            Assert.StartsWith("A B", text);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Store_RejectsBadFileNames()
    {
        string dir = TempDir();
        try
        {
            var store = new FileSystemGraphStore(dir);
            foreach (var bad in new[] { "../secret.txt", "a/b.csv", "..", "a\\b.csv", "  " })
                Assert.Throws<GraphFormatException>(() => store.ReadGraphFile(bad));
            Assert.Throws<FileNotFoundException>(() => store.ReadGraphFile("missing.csv"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Store_PresetFromRealDataFolder_Parses()
    {
        // Настоящая папка Data проекта: все заготовленные таблицы должны разбираться.
        string dataDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "LabApp", "Data");
        if (!Directory.Exists(dataDir))
            return; // запущено вне репозитория — проверка выполняется в CI из репозитория

        var store = new FileSystemGraphStore(dataDir);
        foreach (var file in store.ListGraphs())
        {
            string text = store.ReadGraphFile(file.FileName);
            var res = GraphFileIO.Import(file.FileName, text);
            Assert.True(res.Ok, $"{file.FileName}: {string.Join(" | ", res.Errors)}");
            Assert.True(res.Graph!.Nodes.Count > 0);
        }
        Assert.Equal(7, store.ListGraphs().Count);
    }
}
