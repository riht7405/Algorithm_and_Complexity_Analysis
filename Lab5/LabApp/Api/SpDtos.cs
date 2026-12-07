using LabApp.Core.Graphs;

namespace LabApp.Api;

// ---------- Запросы задания 4 (кратчайший путь) ----------

/// <summary>Запуск поиска кратчайшего пути: от вершины FromId к вершине ToId — обе выбирает пользователь.</summary>
public sealed record SpRunRequest(GraphStateDto Graph, int FromId, int ToId);

// ---------- Ответы ----------

/// <summary>Известное расстояние до вершины на текущем шаге.</summary>
public sealed record SpDistDto(int NodeId, int Dist);

/// <summary>Предыдущая вершина на текущем известном пути (null — сама начальная вершина).</summary>
public sealed record SpPrevDto(int NodeId, int? PrevId);

/// <summary>Один шаг поиска кратчайшего пути: полный снимок состояния для визуализации.</summary>
public sealed record SpStepDto(
    int Index,
    string Kind,
    string Text,
    int? CurId,
    int? ActiveEdgeId,
    string? EdgeKind,
    List<SpDistDto> Dists,
    List<int> Settled,
    List<SpPrevDto> Prevs,
    List<int> TreeEdges,
    List<int> Skipped,
    List<int> PathNodes,
    List<int> PathEdges,
    int? TotalCost);

public sealed record SpResponse(List<SpStepDto> Steps);

/// <summary>Разбор шагов поиска кратчайшего пути в DTO.</summary>
public static class SpDtoMapper
{
    public static SpResponse ToResponse(List<SpStep> steps) => new(steps
        .Select((s, i) => new SpStepDto(
            i, s.Kind, s.Text, s.CurId, s.ActiveEdgeId, s.EdgeKind,
            s.Dists.Select(d => new SpDistDto(d.NodeId, d.Dist)).ToList(),
            s.Settled.ToList(),
            s.Prevs.Select(p => new SpPrevDto(p.NodeId, p.PrevId)).ToList(),
            s.TreeEdges.ToList(), s.Skipped.ToList(), s.PathNodes.ToList(), s.PathEdges.ToList(),
            s.TotalCost))
        .ToList());
}
