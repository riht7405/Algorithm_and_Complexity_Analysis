using LabApp.Core;
using LabApp.Core.Graphs;
using Xunit;

namespace LabApp.Tests;

/// <summary>Заголовки и явные раскладки пресетов из presets.json: смешанный формат
/// (строка-заголовок или объект с title и points) и применение точек к графу.</summary>
public class PresetLayoutTests
{
    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "lab5-presets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Store_ParsesMixedTitlesAndPoints()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "plain.csv"), ";A\r\nA;0\r\n");
            File.WriteAllText(Path.Combine(dir, "laid.csv"), ";A\r\nA;0\r\n");
            File.WriteAllText(Path.Combine(dir, "presets.json"), """
                {
                  "plain.csv": "Простой заголовок",
                  "laid.csv": {
                    "title": "С раскладкой",
                    "points": [[500, 60], [900, 2000], [0, 0]]
                  }
                }
                """);
            var store = new FileSystemGraphStore(dir);

            var files = store.ListGraphs().ToDictionary(f => f.FileName, f => f.Title);
            Assert.Equal("Простой заголовок", files["plain.csv"]);
            Assert.Equal("С раскладкой", files["laid.csv"]);

            Assert.Null(store.LayoutOf("plain.csv"));
            var pts = store.LayoutOf("laid.csv");
            Assert.NotNull(pts);
            Assert.Equal(3, pts!.Count);
            // Точки в границах поля: 900/2000 и 0/0 обрезаются до 45..955 / 45..575.
            Assert.Equal((500, 60), (pts[0].X, pts[0].Y));
            Assert.Equal(575, pts[1].Y);
            Assert.Equal(45, pts[2].X);
            Assert.Equal(45, pts[2].Y);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Store_BrokenPresetsJson_DoesNotBreakListing()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "plain.csv"), ";A\r\nA;0\r\n");
            File.WriteAllText(Path.Combine(dir, "presets.json"), "{ это не json ");
            var store = new FileSystemGraphStore(dir);
            var files = store.ListGraphs().ToDictionary(f => f.FileName, f => f.Title);
            Assert.Equal("plain", files["plain.csv"]); // имя файла вместо заголовка
            Assert.Null(store.LayoutOf("plain.csv"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Apply_MovesNodesInMatrixRowOrder()
    {
        // Строки матрицы: S, A, T — раскладка из presets.json применяется в этом порядке.
        string csv = """
            ;S;A;T
            S;0;5;0
            A;0;0;7
            T;0;0;0
            """;
        var res = GraphMatrixIO.ParseMatrixInput(csv, "adj");
        Assert.True(res.Ok);
        var g = GraphMatrixIO.BuildGraph(res);

        PresetLayout.Apply(new List<PresetPoint>
        {
            new(90, 310), new(450, 140), new(890, 310),
        }, g);

        Assert.Equal(("S", 90, 310), (g.Nodes[0].Name, g.Nodes[0].X, g.Nodes[0].Y));
        Assert.Equal(("A", 450, 140), (g.Nodes[1].Name, g.Nodes[1].X, g.Nodes[1].Y));
        Assert.Equal(("T", 890, 310), (g.Nodes[2].Name, g.Nodes[2].X, g.Nodes[2].Y));
    }

    [Fact]
    public void Apply_NullOrEmptyPoints_LeavesLayoutAsIs()
    {
        var g = new GraphState();
        g.AddNode("A", 100, 200);
        PresetLayout.Apply(null, g);
        Assert.Equal((100, 200), (g.Nodes[0].X, g.Nodes[0].Y));
        PresetLayout.Apply([], g);
        Assert.Equal((100, 200), (g.Nodes[0].X, g.Nodes[0].Y));
    }
}
