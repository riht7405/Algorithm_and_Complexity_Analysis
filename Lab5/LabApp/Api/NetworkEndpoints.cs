using LabApp.Core;
using LabApp.Core.Graphs;
using LabApp.Core.Networks;
using Microsoft.AspNetCore.Mvc;

namespace LabApp.Api;

/// <summary>
/// Все API-маршруты задания 2: список заготовленных сетей, применение матрицы
/// пропускных способностей, загрузка/сохранение файлов, операции редактирования
/// транспортной сети и пошаговый поиск максимального потока.
/// </summary>
public static class NetworkEndpoints
{
    public static void MapNetworkEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // Список заготовленных сетей в папке Data/Networks.
        api.MapGet("/networks", (INetworkStore store) =>
            Results.Ok(store.ListGraphs()
                .Select(f => new GraphListDto(f.FileName, f.Title, f.SizeBytes))));

        // Заготовленная сеть: прочитать файл, разобрать матрицу и назначить исток/сток.
        // Если для пресета в presets.json заданы координаты — узлы расставляются по ним.
        api.MapPost("/networks/preset", (NetworkPresetRequest req, INetworkStore store) =>
        {
            try
            {
                string text = store.ReadGraphFile(req.FileName);
                var res = NetworkFileIO.Import(req.FileName, text);
                if (!res.Ok)
                    return Results.BadRequest(new { errors = res.Errors });
                var net = res.Network!;
                PresetLayout.Apply(store.LayoutOf(req.FileName), net.Graph);
                string title = store.ListGraphs().FirstOrDefault(f => f.FileName == req.FileName)?.Title ?? req.FileName;
                string message = $"Заготовка «{title}» загружена: {net.Graph.Nodes.Count} узлов, {net.Graph.Edges.Count} рёбер; " +
                                 $"исток «{net.Graph.NodeById(net.SourceId)!.Name}», сток «{net.Graph.NodeById(net.SinkId)!.Name}»";
                return Results.Ok(NetworkDtoMapper.ToView(net, message, res.Warnings, res.Type));
            }
            catch (Exception ex) when (ex is FileNotFoundException or GraphFormatException)
            {
                return ApiError(ex);
            }
        });

        // Введённая матрица пропускных способностей: проверить (со всеми ошибками) и собрать сеть.
        api.MapPost("/networks/apply", (NetworkApplyRequest req) =>
        {
            try
            {
                var (net, errors, warnings) = NetworkFileIO.BuildFromMatrixText(req.Text);
                if (net == null)
                    return Results.BadRequest(new { errors });
                string message = $"Сеть построена: {net.Graph.Nodes.Count} узлов, {net.Graph.Edges.Count} рёбер; " +
                                 $"исток «{net.Graph.NodeById(net.SourceId)!.Name}», сток «{net.Graph.NodeById(net.SinkId)!.Name}».";
                return Results.Ok(NetworkDtoMapper.ToView(net, message, warnings, "adj"));
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });

        // Файл с сетью: JSON «lab5-network» или CSV/TXT с матрицей пропускных способностей.
        api.MapPost("/networks/import", (NetworkImportRequest req) =>
        {
            try
            {
                var res = NetworkFileIO.Import(req.FileName, req.Text);
                if (!res.Ok)
                    return Results.BadRequest(new { errors = res.Errors });
                var net = res.Network!;
                string message = res.Type == "json"
                    ? $"Сеть загружена из файла: {net.Graph.Nodes.Count} узлов, {net.Graph.Edges.Count} рёбер"
                    : $"Сеть построена: {net.Graph.Nodes.Count} узлов, {net.Graph.Edges.Count} рёбер";
                return Results.Ok(NetworkDtoMapper.ToView(net, message, res.Warnings, res.Type));
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });

        // Сохранение сети в файл: JSON с координатами, истоком и стоком либо матрица в CSV.
        api.MapPost("/networks/export", (NetworkExportRequest req) =>
        {
            try
            {
                var net = NetworkDtoMapper.FromStateDto(req.Network);
                if (req.Format == "json")
                    return Results.Ok(new ExportedFileDto("network.json", NetworkFileIO.ToJson(net), "application/json"));
                if (req.Format == "adj")
                {
                    var (fileName, content, mime) = NetworkFileIO.ToCsv(net);
                    return Results.Ok(new ExportedFileDto(fileName, content, mime));
                }
                return Results.BadRequest(new { error = "Неизвестный формат сохранения: " + req.Format });
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });

        // Пересчёт вида сети (матрица, текст) — используется при отмене действий и черновике.
        api.MapPost("/network/view", (NetworkViewRequest req) =>
        {
            try
            {
                var net = NetworkDtoMapper.FromStateDto(req.Network);
                return Results.Ok(NetworkDtoMapper.ToView(net));
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });

        // Операция редактирования: узлы, рёбра, пропускные способности, исток, сток, очистка.
        api.MapPost("/network/edit", (NetworkEditRequest req) =>
        {
            try
            {
                var net = NetworkDtoMapper.FromStateDto(req.Network);
                string message = ApplyEdit(net, req);
                return Results.Ok(NetworkDtoMapper.ToView(net, message));
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });

        // Предпросмотр удаления «с потомками»: имена узлов, которые исчезнут вместе с элементом.
        api.MapPost("/network/cascade-preview", (NetworkCascadePreviewRequest req) =>
        {
            try
            {
                var net = NetworkDtoMapper.FromStateDto(req.Network);
                List<int> doomed = req.Kind == "edge"
                    ? net.CascadePreviewEdge(req.Id)
                    : net.CascadePreviewNode(req.Id);
                var names = doomed
                    .Select(id => net.NodeById(id)?.Name)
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

        // Пошаговый поиск максимального потока (Эдмондс–Карп) от истока к стоку.
        api.MapPost("/network/flow", (NetworkFlowRequest req) =>
        {
            try
            {
                var net = NetworkDtoMapper.FromStateDto(req.Network);
                var steps = MaxFlow.BuildSteps(net);
                var dtos = steps.Select((s, i) => new FlowStepDto(
                        i, s.Kind, s.Text, s.CurId, s.ActiveEdgeId, s.EdgeKind,
                        s.Agenda.ToList(), s.Visited.ToList(),
                        s.Flows.Select(f => new EdgeFlowDto(f.EdgeId, f.Flow)).ToList(),
                        s.Path.Select(h => new PathHopDto(h.EdgeId, h.Forward)).ToList(),
                        s.CutEdges.ToList(), s.FlowValue, s.Phase))
                    .ToList();
                return Results.Ok(new FlowResponse(dtos));
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });
    }

    /// <summary>Выполнить операцию редактирования сети. Возвращает текст для тоста (пустой — если тост не нужен).</summary>
    private static string ApplyEdit(NetworkState net, NetworkEditRequest req)
    {
        switch (req.Op)
        {
            case "addNode":
            {
                var node = net.AddNode(null, req.X ?? 500, req.Y ?? 300);
                return $"Узел «{node.Name}» добавлен";
            }
            case "renameNode":
                return net.RenameNode(req.Id ?? 0, req.Name);

            case "deleteNode":
            case "deleteNodeCascade":
            {
                var namesBefore = net.Graph.Nodes.ToDictionary(n => n.Id, n => n.Name);
                var outcome = req.Op == "deleteNodeCascade"
                    ? net.DeleteNodeCascade(req.Id ?? 0)
                    : net.DeleteNodeOnly(req.Id ?? 0);
                return NetworkState.DeleteMessage(outcome, id => namesBefore.GetValueOrDefault(id));
            }
            case "deleteEdge":
            case "deleteEdgeCascade":
            {
                var namesBefore = net.Graph.Nodes.ToDictionary(n => n.Id, n => n.Name);
                var outcome = req.Op == "deleteEdgeCascade"
                    ? net.DeleteEdgeCascade(req.Id ?? 0)
                    : net.DeleteEdgeOnly(req.Id ?? 0);
                return NetworkState.DeleteMessage(outcome, id => namesBefore.GetValueOrDefault(id));
            }
            case "addEdge":
            {
                net.AddEdge(req.FromId ?? 0, req.ToId ?? 0, 1);
                return "Ребро добавлено (пропускная способность 1) — задай её в панели свойств";
            }
            case "setCapacity":
                return net.SetCapacity(req.Id ?? 0, req.W ?? 0);

            case "flipEdge":
                return net.FlipEdge(req.Id ?? 0);

            case "setSource":
                return net.SetSource(req.Id ?? 0);

            case "setSink":
                return net.SetSink(req.Id ?? 0);

            case "clear":
                return net.Clear();

            default:
                throw new GraphFormatException("Неизвестная операция: " + req.Op);
        }
    }

    private static IResult ApiError(Exception ex) =>
        ex is FileNotFoundException
            ? Results.NotFound(new { error = ex.Message })
            : Results.BadRequest(new { error = ex.Message });
}
