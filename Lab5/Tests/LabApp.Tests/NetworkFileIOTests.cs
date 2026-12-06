using LabApp.Core;
using LabApp.Core.Graphs;
using LabApp.Core.Networks;
using Xunit;

namespace LabApp.Tests;

/// <summary>Задание 2: сохранение/загрузка транспортной сети — JSON «lab5-network»,
/// матрицы пропускных способностей в CSV и хранилище пресетов Data/Networks.</summary>
public class NetworkFileIOTests
{
    private static NetworkState SampleNetwork()
    {
        var net = new NetworkState();
        var s = net.AddNode("S", 90, 310).Id;
        var a = net.AddNode("A", 450, 150).Id;
        var b = net.AddNode("B", 450, 480).Id;
        var t = net.AddNode("T", 890, 310).Id;
        net.AddEdge(s, a, 10);
        net.AddEdge(s, b, 5);
        net.AddEdge(a, b, 4);
        net.AddEdge(b, t, 12);
        net.AddEdge(a, t, 7);
        net.SetSource(s);
        net.SetSink(t);
        return net;
    }

    // ---------- JSON ----------

    [Fact]
    public void Json_RoundTrip_RestoresNetwork()
    {
        var net = SampleNetwork();
        string json = NetworkFileIO.ToJson(net);

        var res = NetworkFileIO.Import("network.json", json);
        Assert.True(res.Ok, string.Join("; ", res.Errors));
        var restored = res.Network!;
        Assert.Equal("json", res.Type);

        Assert.Equal(
            net.Graph.Nodes.Select(n => n.Name),
            restored.Graph.Nodes.Select(n => n.Name));
        Assert.Equal(
            net.Graph.Edges.Select(e => (net.Graph.NodeById(e.From)!.Name, net.Graph.NodeById(e.To)!.Name, e.W)),
            restored.Graph.Edges.Select(e => (restored.Graph.NodeById(e.From)!.Name, restored.Graph.NodeById(e.To)!.Name, e.W)));
        Assert.Equal("S", restored.Graph.NodeById(restored.SourceId)!.Name);
        Assert.Equal("T", restored.Graph.NodeById(restored.SinkId)!.Name);
    }

    [Fact]
    public void Json_MissingSourceSink_AutoAssignsWithWarning()
    {
        string json = """
            {
              "format": "lab5-network",
              "nodes": [{"name": "S"}, {"name": "A"}, {"name": "T"}],
              "edges": [{"from": 0, "to": 1, "c": 4}, {"from": 1, "to": 2, "c": 6}]
            }
            """;
        var res = NetworkFileIO.Import("net.json", json);
        Assert.True(res.Ok);
        var net = res.Network!;
        Assert.Equal("S", net.Graph.NodeById(net.SourceId)!.Name);
        Assert.Equal("T", net.Graph.NodeById(net.SinkId)!.Name);
        Assert.Contains(res.Warnings, w => w.Contains("автоматически"));
    }

    [Fact]
    public void Json_SourceEqualsSink_IsRejected()
    {
        string json = """
            {
              "format": "lab5-network",
              "nodes": [{"name": "S"}, {"name": "T"}],
              "edges": [{"from": 0, "to": 1, "c": 4}],
              "source": 0,
              "sink": 0
            }
            """;
        var res = NetworkFileIO.Import("net.json", json);
        Assert.False(res.Ok);
        Assert.Contains(res.Errors, e => e.Contains("исток и сток совпадают"));
    }

    [Fact]
    public void Json_GraphFileOfTask1_IsAcceptedWithWarning()
    {
        // Файл формата задания 1 (lab5-graph) читается: вес = пропускная способность.
        string json = """
            {
              "format": "lab5-graph",
              "directed": true,
              "nodes": [{"name": "S"}, {"name": "A"}, {"name": "T"}],
              "edges": [{"from": 0, "to": 1, "w": 3}, {"from": 1, "to": 2, "w": 5}]
            }
            """;
        var res = NetworkFileIO.Import("graph.json", json);
        Assert.True(res.Ok);
        Assert.Equal(5, res.Network!.Graph.Edges[1].W);
        Assert.Contains(res.Warnings, w => w.Contains("lab5-graph"));
    }

    [Fact]
    public void Json_NotOurFormat_IsRejected()
    {
        var res = NetworkFileIO.Import("net.json", """{"hello": "world"}""");
        Assert.False(res.Ok);
        Assert.Contains(res.Errors, e => e.Contains("lab5-network"));
    }

    // ---------- CSV: матрица пропускных способностей ----------

    [Fact]
    public void Csv_AsymmetricMatrix_BuildsDirectedNetwork()
    {
        var csv = """
            ;S;A;T
            S;0;5;0
            A;0;0;7
            T;0;0;0
            """;
        var res = NetworkFileIO.Import("net.csv", csv);
        Assert.True(res.Ok, string.Join("; ", res.Errors));
        var net = res.Network!;
        Assert.Equal("adj", res.Type);
        Assert.Equal(2, net.Graph.Edges.Count); // S→A и A→T
        Assert.Equal(5, net.Graph.Edges[0].W);
        Assert.Equal("S", net.Graph.NodeById(net.SourceId)!.Name);
        Assert.Equal("T", net.Graph.NodeById(net.SinkId)!.Name);
    }

    [Fact]
    public void Csv_SymmetricMatrix_BuildsCounterDirections()
    {
        var csv = """
            ;A;B
            A;0;4
            B;4;0
            """;
        var res = NetworkFileIO.Import("net.csv", csv);
        Assert.True(res.Ok);
        var net = res.Network!;
        Assert.Equal(2, net.Graph.Edges.Count); // A→B и B→A
        Assert.Contains(res.Warnings, w => w.Contains("встречных рёбер"));
    }

    [Fact]
    public void Csv_DiagonalLoop_IsRejected()
    {
        var csv = """
            ;A;B
            A;3;0
            B;0;0
            """;
        var res = NetworkFileIO.Import("net.csv", csv);
        Assert.False(res.Ok);
        Assert.Contains(res.Errors, e => e.Contains("петля"));
    }

    [Fact]
    public void Csv_RoundTrip_KeepsCapacities()
    {
        var net = SampleNetwork();
        var (fileName, content, _) = NetworkFileIO.ToCsv(net);
        Assert.Equal("network_matrix.csv", fileName);
        var res = NetworkFileIO.Import(fileName, content);
        Assert.True(res.Ok);
        var restored = res.Network!;
        Assert.Equal(
            net.Graph.Edges.Select(e => e.W).OrderBy(w => w),
            restored.Graph.Edges.Select(e => e.W).OrderBy(w => w));
        // Исток и сток после CSV — первая и последняя вершины (порядок сохраняется в матрице).
        Assert.Equal("S", restored.Graph.NodeById(restored.SourceId)!.Name);
        Assert.Equal("T", restored.Graph.NodeById(restored.SinkId)!.Name);
    }

    // ---------- хранилище пресетов ----------

    [Fact]
    public void NetworkStore_ListsPresetFiles()
    {
        // Папка Data/Networks проекта LabApp (тесты запускаются из репозитория лабораторной).
        string dataDir = FindDataNetworksDir();
        var store = new FileSystemGraphStore(dataDir);
        var files = store.ListGraphs();
        Assert.Contains(files, f => f.FileName == "network-classic.csv");
        Assert.Contains(files, f => f.FileName == "network-city.csv");
        Assert.Equal("Классическая сеть (макс. поток 23)",
            files.First(f => f.FileName == "network-classic.csv").Title);

        string text = store.ReadGraphFile("network-classic.csv");
        var res = NetworkFileIO.Import("network-classic.csv", text);
        Assert.True(res.Ok);
        Assert.Equal(MaxFlowTests.ClassicFlow, MaxFlow.MaxFlowValue(res.Network!));
    }

    private static string FindDataNetworksDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "LabApp", "Data", "Networks");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent!;
        }
        throw new InvalidOperationException("Не найдена папка LabApp/Data/Networks");
    }
}
