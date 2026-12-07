using LabApp.Core.Graphs;

namespace LabApp.Api;

// ---------- Запросы задания 3 (минимальное остовное дерево) ----------

/// <summary>Запуск построения остовного дерева: «prim» или «kruskal»; для Краскала старт не важен.</summary>
public sealed record MstRunRequest(GraphStateDto Graph, string Algo, int StartId);

/// <summary>Сохранение остовного дерева в файл: «json» — дерево с координатами, «csv» — матрица смежности дерева.</summary>
public sealed record MstExportRequest(GraphStateDto Graph, string Algo, int StartId, string Format);

// ---------- Ответы ----------

/// <summary>Один шаг построения остовного дерева: полный снимок состояния для визуализации.</summary>
public sealed record MstStepDto(
    int Index,
    string Kind,
    string Text,
    int? CurId,
    int? ActiveEdgeId,
    string? EdgeKind,
    List<int> InTree,
    List<int> TreeEdges,
    List<int> Candidates,
    List<int> Rejected,
    int TotalWeight,
    int Phase);

public sealed record MstResponse(List<MstStepDto> Steps);

/// <summary>Построение и разбор шагов минимального остовного дерева.</summary>
public static class MstDtoMapper
{
    public static MstResponse ToResponse(List<MstStep> steps) => new(steps
        .Select((s, i) => new MstStepDto(
            i, s.Kind, s.Text, s.CurId, s.ActiveEdgeId, s.EdgeKind,
            s.InTree.ToList(), s.TreeEdges.ToList(), s.Candidates.ToList(), s.Rejected.ToList(),
            s.TotalWeight, s.Phase))
        .ToList());
}
