using LabApp.Api;
using LabApp.Core.Graphs;
using Microsoft.AspNetCore.Mvc;

namespace LabApp.Api;

/// <summary>
/// API-маршруты задания 3: пошаговое построение минимального остовного дерева
/// (алгоритмы Прима и Краскала) и сохранение остовного дерева в файл. Редактор графа
/// (пресеты, применение матрицы, импорт/экспорт, редактирование) — общие маршруты
/// задания 1 в GraphEndpoints: остовное дерево строится по тому же графу.
/// </summary>
public static class MstEndpoints
{
    public static void MapMstEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // Пошаговое построение минимального остовного дерева: Прим (от вершины) или Краскал (сортировка рёбер).
        api.MapPost("/mst/run", (MstRunRequest req) =>
        {
            try
            {
                var g = DtoMapper.FromStateDto(req.Graph);
                var steps = Mst.BuildSteps(g, req.Algo, req.StartId);
                return Results.Ok(MstDtoMapper.ToResponse(steps));
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });

        // Сохранение остовного дерева: JSON (вершины с координатами, рёбра дерева, вес)
        // или CSV (матрица смежности дерева). Дерево строится на сервере за один вызов.
        api.MapPost("/mst/export-tree", (MstExportRequest req) =>
        {
            try
            {
                var g = DtoMapper.FromStateDto(req.Graph);
                string algo = req.Algo == "kruskal" ? "kruskal" : "prim";
                var (edgeIds, total) = Mst.BuildFinal(g, algo, req.StartId);
                if (req.Format == "json")
                    return Results.Ok(new ExportedFileDto(
                        "spanning-tree.json", MstFileIO.ToTreeJson(g, edgeIds, total, algo), "application/json"));
                if (req.Format == "csv")
                    return Results.Ok(new ExportedFileDto(
                        "spanning-tree.csv", MstFileIO.ToTreeCsv(g, edgeIds), "text/csv"));
                return Results.BadRequest(new { error = "Неизвестный формат сохранения дерева: " + req.Format });
            }
            catch (GraphFormatException ex)
            {
                return ApiError(ex);
            }
        });
    }

    private static IResult ApiError(Exception ex) => Results.BadRequest(new { error = ex.Message });
}
