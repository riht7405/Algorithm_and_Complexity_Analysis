using LabApp.Core.Graphs;

namespace LabApp.Core.Networks;

/// <summary>
/// Транспортная сеть для задания 2: ориентированный граф с пропускными способностями
/// рёбер, исток и сток. Модель графа переиспользуется из задания 1 (GraphState в режиме
/// «ориентированный»), вес ребра играет роль пропускной способности (целое от 1 до 999).
/// Все операции редактирования проверяют корректность; при ошибке выбрасывается
/// GraphFormatException с понятным сообщением.
/// </summary>
public sealed class NetworkState
{
    public NetworkState()
    {
        Graph = new GraphState { Directed = true };
    }

    public NetworkState(GraphState graph)
    {
        graph.Directed = true; // сеть всегда ориентированная, что бы ни пришло в запросе
        Graph = graph;
    }

    public GraphState Graph { get; }

    /// <summary>Исток (Id вершины). 0 — ещё не назначен.</summary>
    public int SourceId { get; set; }

    /// <summary>Сток (Id вершины). 0 — ещё не назначен.</summary>
    public int SinkId { get; set; }

    public GraphNode? NodeById(int id) => Graph.NodeById(id);
    public GraphEdge? EdgeById(int id) => Graph.EdgeById(id);

    // ---------- вершины ----------

    /// <summary>Добавить узел. Первый узел становится истоком, второй — стоком (потом можно сменить).</summary>
    public GraphNode AddNode(string? name, double x, double y)
    {
        var node = Graph.AddNode(name, x, y);
        if (SourceId == 0)
            SourceId = node.Id;
        else if (SinkId == 0 && node.Id != SourceId)
            SinkId = node.Id;
        return node;
    }

    public string RenameNode(int id, string? name) => Graph.RenameNode(id, name);

    // ---------- рёбра ----------

    /// <summary>Добавить ребро с пропускной способностью (по умолчанию 1).
    /// Встречные рёбра A→B и B→A разрешены — это разные дуги сети.</summary>
    public GraphEdge AddEdge(int fromId, int toId, int capacity = 1) => Graph.AddEdge(fromId, toId, capacity);

    /// <summary>Изменить пропускную способность ребра.</summary>
    public string SetCapacity(int id, int capacity) => Graph.SetWeight(id, capacity);

    /// <summary>Развернуть направление ребра.</summary>
    public string FlipEdge(int id) => Graph.FlipEdge(id);

    // ---------- исток и сток ----------

    /// <summary>Назначить исток. Исток и сток должны быть разными вершинами.</summary>
    public string SetSource(int id)
    {
        if (NodeById(id) == null)
            throw new GraphFormatException("Вершина не найдена.");
        if (SinkId != 0 && id == SinkId)
            throw new GraphFormatException("Исток и сток должны быть разными вершинами — эта вершина сейчас назначена стоком.");
        if (SourceId == id)
            return "";
        SourceId = id;
        return $"Исток — вершина «{NodeById(id)!.Name}»";
    }

    /// <summary>Назначить сток. Исток и сток должны быть разными вершинами.</summary>
    public string SetSink(int id)
    {
        if (NodeById(id) == null)
            throw new GraphFormatException("Вершина не найдена.");
        if (SourceId != 0 && id == SourceId)
            throw new GraphFormatException("Исток и сток должны быть разными вершинами — эта вершина сейчас назначена истоком.");
        if (SinkId == id)
            return "";
        SinkId = id;
        return $"Сток — вершина «{NodeById(id)!.Name}»";
    }

    // ---------- удаление (два режима, как в задании 1) ----------

    /// <summary>Удалить узел (только его и его рёбра). Исток/сток переназначаются автоматически.</summary>
    public DeleteOutcome DeleteNodeOnly(int id)
    {
        var outcome = Graph.DeleteNodeOnly(id);
        FixSourceSinkAfterDelete();
        return outcome;
    }

    /// <summary>Часть, «висящая» на узле: достижимая из него, но недостижимая от истока без него.</summary>
    public List<int> CascadePreviewNode(int id) =>
        Graph.CascadePreviewNode(id, SourceId != 0 ? SourceId : null);

    /// <summary>Удалить узел вместе с «висящей» на нём частью сети.</summary>
    public DeleteOutcome DeleteNodeCascade(int id)
    {
        var outcome = Graph.DeleteNodeCascade(id, SourceId != 0 ? SourceId : null);
        FixSourceSinkAfterDelete();
        return outcome;
    }

    /// <summary>Удалить ребро (только само ребро).</summary>
    public DeleteOutcome DeleteEdgeOnly(int id) => Graph.DeleteEdgeOnly(id);

    /// <summary>Часть, теряющая связь с истоком после удаления ребра.</summary>
    public List<int> CascadePreviewEdge(int id) =>
        Graph.CascadePreviewEdge(id, SourceId != 0 ? SourceId : null);

    /// <summary>Удалить ребро вместе с «висящей» на нём частью сети.</summary>
    public DeleteOutcome DeleteEdgeCascade(int id)
    {
        var outcome = Graph.DeleteEdgeCascade(id, SourceId != 0 ? SourceId : null);
        FixSourceSinkAfterDelete();
        return outcome;
    }

    /// <summary>Очистить сеть целиком.</summary>
    public string Clear()
    {
        Graph.Clear();
        SourceId = 0;
        SinkId = 0;
        return "Сеть очищена";
    }

    /// <summary>После удаления узла держим исток и сток валидными и разными (когда это возможно).</summary>
    private void FixSourceSinkAfterDelete()
    {
        if (SourceId != 0 && NodeById(SourceId) == null)
            SourceId = Graph.Nodes.Count > 0 ? Graph.Nodes[0].Id : 0;
        if (SinkId != 0 && NodeById(SinkId) == null)
            SinkId = Graph.Nodes.Count > 0 ? Graph.Nodes[^1].Id : 0;
        if (SourceId != 0 && SinkId == SourceId && Graph.Nodes.Count > 1)
            SinkId = Graph.Nodes.Last(n => n.Id != SourceId).Id;
    }

    /// <summary>Текст для тоста после удаления — тот же, что в редакторе графа.</summary>
    public static string DeleteMessage(DeleteOutcome outcome, Func<int, string?> nameOf) =>
        GraphState.DeleteMessage(outcome, nameOf);
}
