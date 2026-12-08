using LabApp.Core.Graphs;

namespace LabApp.Api;

// ---------- Состояние графа (передаётся в каждом запросе редактора) ----------

public sealed record NodeDto(int Id, string Name, double X, double Y);
public sealed record EdgeDto(int Id, int From, int To, int W);

/// <summary>Полное состояние графа редактора: вершины, рёбра и счётчики Id.</summary>
public sealed record GraphStateDto(bool Directed, List<NodeDto> Nodes, List<EdgeDto> Edges, int SeqNode, int SeqEdge);

// ---------- Матрицы ----------

public sealed record AdjMatrixDto(List<string> Rows, List<string> Cols, List<List<int>> Data);
public sealed record IncMatrixDto(List<string> Rows, List<string> Cols, List<string> Legend, List<List<int>> Data);

/// <summary>Полный вид графа: состояние, текст матрицы для поля ввода, обе матрицы, предупреждения и сообщение.
/// Type — как получен граф: «adj», «inc» или «json» (null, если граф не менялся).</summary>
public sealed record GraphViewDto(
    GraphStateDto Graph,
    string MatrixText,
    AdjMatrixDto Adj,
    IncMatrixDto Inc,
    List<string> Warnings,
    string? Message,
    string? Type = null);

// ---------- Запросы ----------

/// <summary>Загрузка заготовленной таблицы из папки Data.</summary>
public sealed record PresetRequest(string FileName);

/// <summary>Проверка и применение введённой матрицы: «adj» — смежность, «inc» — инцидентность.</summary>
public sealed record ApplyMatrixRequest(string Text, string Type);

/// <summary>Загрузка графа из файла: JSON или CSV/TXT с матрицей (тип определяется автоматически).</summary>
public sealed record ImportFileRequest(string FileName, string Text);

/// <summary>Экспорт текущего графа: «json» — граф с координатами, «adj»/«inc» — матрицы в CSV.</summary>
public sealed record ExportRequest(GraphStateDto Graph, string Format);

/// <summary>Пересчёт вида графа (матрицы и текст) без изменения графа.</summary>
public sealed record ViewRequest(GraphStateDto Graph);

/// <summary>Операция редактирования. Op — имя операции, остальные поля — её параметры.</summary>
public sealed record EditRequest(
    GraphStateDto Graph,
    string Op,
    int? Id,
    int? RootId,
    string? Name,
    double? X,
    double? Y,
    int? FromId,
    int? ToId,
    int? W,
    bool? Directed);

/// <summary>Предпросмотр «висящей» части: какие вершины исчезнут при удалении «с потомками».</summary>
public sealed record CascadePreviewRequest(GraphStateDto Graph, string Kind, int Id, int? RootId);

/// <summary>Запуск обхода: «bfs» или «dfs» от стартовой вершины.</summary>
public sealed record TraversalRequest(GraphStateDto Graph, string Algo, int StartId);

// ---------- Ответы ----------

public sealed record GraphListDto(string FileName, string Title, long SizeBytes);
public sealed record ExportedFileDto(string FileName, string Content, string Mime);
public sealed record CascadePreviewDto(List<string> Names);

/// <summary>Один шаг обхода: снимок состояния для визуализации. TreeWeight — суммарный вес
/// пройденных рёбер (рёбер дерева обхода) на момент шага; в итоговом шаге это ответ задачи.</summary>
public sealed record TraversalStepDto(
    int Index,
    string Kind,
    string Text,
    int? CurId,
    int? ActiveEdgeId,
    string? EdgeKind,
    List<int> Agenda,
    List<int> Visited,
    List<int> Order,
    List<int> TreeEdges,
    int TreeWeight = 0);

public sealed record TraversalResponse(List<TraversalStepDto> Steps);

// ---------- Преобразования ----------

public static class DtoMapper
{
    /// <summary>Состояние графа → DTO.</summary>
    public static GraphStateDto ToStateDto(GraphState g) => new(
        g.Directed,
        g.Nodes.Select(n => new NodeDto(n.Id, n.Name, n.X, n.Y)).ToList(),
        g.Edges.Select(e => new EdgeDto(e.Id, e.From, e.To, e.W)).ToList(),
        g.SeqNode,
        g.SeqEdge);

    /// <summary>DTO → состояние графа. Ошибки структуры состояния сообщаются пользователю как есть.</summary>
    public static GraphState FromStateDto(GraphStateDto? dto)
    {
        if (dto == null || dto.Nodes == null || dto.Edges == null)
            throw new GraphFormatException("В запросе нет состояния графа.");
        var g = new GraphState { Directed = dto.Directed, SeqNode = dto.SeqNode, SeqEdge = dto.SeqEdge };
        foreach (var n in dto.Nodes)
            g.Nodes.Add(new GraphNode(n.Id, n.Name ?? string.Empty, n.X, n.Y));
        foreach (var e in dto.Edges)
            g.Edges.Add(new GraphEdge(e.Id, e.From, e.To, e.W));
        if (g.Nodes.Any(n => g.Nodes.Count(x => x.Id == n.Id) > 1)
            || g.Edges.Any(e => g.Edges.Count(x => x.Id == e.Id) > 1))
            throw new GraphFormatException("Состояние графа повреждено: повторяющиеся идентификаторы.");
        return g;
    }

    public static AdjMatrixDto ToDto(AdjMatrix m) => new(
        m.Rows.ToList(), m.Cols.ToList(), m.Data.Select(r => r.ToList()).ToList());

    public static IncMatrixDto ToDto(IncMatrix m) => new(
        m.Rows.ToList(), m.Cols.ToList(), m.Legend.ToList(), m.Data.Select(r => r.ToList()).ToList());

    /// <summary>Полный вид графа: состояние + текст матрицы + обе матрицы.</summary>
    public static GraphViewDto ToView(GraphState g, string? message = null, List<string>? warnings = null, string? type = null) => new(
        ToStateDto(g),
        GraphMatrixIO.ToMatrixText(g),
        ToDto(GraphMatrixIO.BuildAdjacency(g)),
        ToDto(GraphMatrixIO.BuildIncidence(g)),
        warnings ?? [],
        message,
        type);
}
