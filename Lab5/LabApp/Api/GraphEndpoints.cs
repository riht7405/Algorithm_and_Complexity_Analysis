using LabApp.Core;
using LabApp.Core.Graphs;
using Microsoft.AspNetCore.Mvc;

namespace LabApp.Api;

/// <summary>
/// Все API-маршруты задания 1: список заготовленных таблиц, применение матрицы,
/// загрузка/сохранение файлов, операции редактирования графа и пошаговый обход.
/// Новый маршрут добавляется в этот класс.
/// </summary>
public static class GraphEndpoints
{
    public static void MapGraphEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // Список заготовленных таблиц (пресетов) в папке Data.
        api.MapGet("/graphs", (IGraphStore store) =>
            Results.Ok(store.ListGraphs()
                .Select(f => new GraphListDto(f.FileName, f.Title, f.SizeBytes))));

        // Заготовленная таблица: прочитать файл, разобрать (тип — автоматически) и построить граф.
        // Если для пресета в presets.json заданы координаты — вершины расставляются по ним.
        api.MapPost("/graphs/preset", (PresetRequest req, IGraphStore store) =>
        {
            try
            {
                string text = store.ReadGraphFile(req.FileName);
                var res = GraphFileIO.Import(req.FileName, text);
                if (!res.Ok)
                    return Results.BadRequest(new { errors = res.Errors });
                var g = res.Graph!;
                PresetLayout.Apply(store.LayoutOf(req.FileName), g);
                string title = store.ListGraphs().FirstOrDefault(f => f.FileName == req.FileName)?.Title ?? req.FileName;
                string message = $"Заготовка «{title}» загружена: {g.Nodes.Count} вершин, {g.Edges.Count} рёбер";
                return Results.Ok(DtoMapper.ToView(g, message, res.Warnings, res.Type));
            }
            catch (Exception ex) when (ex is FileNotFoundException or GraphFormatException)
            {
                return ApiError(ex);
            }
        });

        // Введённая матрица: проверить (со всеми ошибками) и построить граф.
        api.MapPost("/graphs/apply", (ApplyMatrixRequest req) =>
        {
            try
            {
                string type = req.Type == "inc" ? "inc" : "adj";
                var res = GraphMatrixIO.ParseMatrixInput(req.Text, type);
                if (!res.Ok)
                    return Results.BadRequest(new { errors = res.Errors });
                var g = GraphMatrixIO.BuildGraph(res);
                string message = $"Граф построен: {g.Nodes.Count} вершин, {g.Edges.Count} рёбер" +
                                 (g.Directed ? " (ориентированный)." : " (неориентированный).");
                return Results.Ok(DtoMapper.ToView(g, message, res.Warnings, type));
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });

        // Файл с графом: JSON «lab5-graph» или CSV/TXT с матрицей (тип — автоматически).
        api.MapPost("/graphs/import", (ImportFileRequest req) =>
        {
            try
            {
                var res = GraphFileIO.Import(req.FileName, req.Text);
                if (!res.Ok)
                    return Results.BadRequest(new { errors = res.Errors });
                var g = res.Graph!;
                string message = res.Type == "json"
                    ? $"Граф загружен из файла: {g.Nodes.Count} вершин, {g.Edges.Count} рёбер"
                    : $"Граф построен: {g.Nodes.Count} вершин, {g.Edges.Count} рёбер" +
                      (g.Directed ? " (ориентированный)." : " (неориентированный).");
                return Results.Ok(DtoMapper.ToView(g, message, res.Warnings, res.Type));
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });

        // Сохранение графа в файл: JSON с координатами и весами либо матрица в CSV.
        api.MapPost("/graphs/export", (ExportRequest req) =>
        {
            try
            {
                var g = DtoMapper.FromStateDto(req.Graph);
                if (req.Format == "json")
                    return Results.Ok(new ExportedFileDto("graph.json", GraphFileIO.ToJson(g), "application/json"));
                if (req.Format == "adj" || req.Format == "inc")
                {
                    var (fileName, content, mime) = GraphFileIO.ToCsv(g, req.Format);
                    return Results.Ok(new ExportedFileDto(fileName, content, mime));
                }
                return Results.BadRequest(new { error = "Неизвестный формат сохранения: " + req.Format });
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });

        // Пересчёт вида графа (матрицы, текст матрицы) — используется при восстановлении черновика.
        api.MapPost("/graph/view", (ViewRequest req) =>
        {
            try
            {
                var g = DtoMapper.FromStateDto(req.Graph);
                return Results.Ok(DtoMapper.ToView(g));
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });

        // Операция редактирования: добавить/переименовать/удалить вершины и рёбра,
        // сменить вес, развернуть ребро, сменить тип графа, очистить поле.
        api.MapPost("/graph/edit", (EditRequest req) =>
        {
            try
            {
                var g = DtoMapper.FromStateDto(req.Graph);
                string message = ApplyEdit(g, req);
                return Results.Ok(DtoMapper.ToView(g, message));
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });

        // Предпросмотр удаления «с потомками»: имена вершин, которые исчезнут вместе с элементом.
        api.MapPost("/graph/cascade-preview", (CascadePreviewRequest req) =>
        {
            try
            {
                var g = DtoMapper.FromStateDto(req.Graph);
                List<int> doomed = req.Kind == "edge"
                    ? g.CascadePreviewEdge(req.Id, req.RootId)
                    : g.CascadePreviewNode(req.Id, req.RootId);
                var names = doomed
                    .Select(id => g.NodeById(id)?.Name)
                    .Where(nm => !string.IsNullOrEmpty(nm))
                    .Select(nm => nm!)
                    .ToList();
                return Results.Ok(new CascadePreviewDto(names));
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });

        // Пошаговый обход взвешенного графа в ширину (bfs) или в глубину (dfs).
        api.MapPost("/traversal", (TraversalRequest req) =>
        {
            try
            {
                var g = DtoMapper.FromStateDto(req.Graph);
                var steps = req.Algo == "dfs"
                    ? Traversal.BuildDfsSteps(g, req.StartId)
                    : Traversal.BuildBfsSteps(g, req.StartId);
                var dtos = steps.Select((s, i) => new TraversalStepDto(
                        i, s.Kind, s.Text, s.CurId, s.ActiveEdgeId, s.EdgeKind,
                        s.Agenda.ToList(), s.Visited.ToList(), s.Order.ToList(), s.TreeEdges.ToList(),
                        s.TreeWeight))
                    .ToList();
                return Results.Ok(new TraversalResponse(dtos));
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });
    }

    /// <summary>Выполнить операцию редактирования. Возвращает текст для тоста (пустой — если тост не нужен).</summary>
    private static string ApplyEdit(GraphState g, EditRequest req)
    {
        switch (req.Op)
        {
            case "addNode":
            {
                var node = g.AddNode(null, req.X ?? 500, req.Y ?? 300);
                return $"Вершина «{node.Name}» добавлена";
            }
            case "renameNode":
                return g.RenameNode(req.Id ?? 0, req.Name);

            case "deleteNode":
            case "deleteNodeCascade":
            {
                var namesBefore = g.Nodes.ToDictionary(n => n.Id, n => n.Name);
                var outcome = req.Op == "deleteNodeCascade"
                    ? g.DeleteNodeCascade(req.Id ?? 0, req.RootId)
                    : g.DeleteNodeOnly(req.Id ?? 0);
                return GraphState.DeleteMessage(outcome, id => namesBefore.GetValueOrDefault(id));
            }
            case "deleteEdge":
            case "deleteEdgeCascade":
            {
                var namesBefore = g.Nodes.ToDictionary(n => n.Id, n => n.Name);
                var outcome = req.Op == "deleteEdgeCascade"
                    ? g.DeleteEdgeCascade(req.Id ?? 0, req.RootId)
                    : g.DeleteEdgeOnly(req.Id ?? 0);
                return GraphState.DeleteMessage(outcome, id => namesBefore.GetValueOrDefault(id));
            }
            case "addEdge":
            {
                g.AddEdge(req.FromId ?? 0, req.ToId ?? 0, 1);
                return "Ребро добавлено (вес 1) — задай вес в панели свойств";
            }
            case "setWeight":
                return g.SetWeight(req.Id ?? 0, req.W ?? 0);

            case "flipEdge":
                return g.FlipEdge(req.Id ?? 0);

            case "setDirected":
                return g.SetDirected(req.Directed ?? false);

            case "clear":
                return g.Clear();

            default:
                throw new GraphFormatException("Неизвестная операция: " + req.Op);
        }
    }

    private static IResult ApiError(Exception ex) =>
        ex is FileNotFoundException
            ? Results.NotFound(new { error = ex.Message })
            : Results.BadRequest(new { error = ex.Message });
}
