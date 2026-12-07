using LabApp.Core.Graphs;
using Microsoft.AspNetCore.Mvc;

namespace LabApp.Api;

/// <summary>
/// API-маршруты задания 4: пошаговый поиск кратчайшего пути между двумя вершинами
/// (алгоритм Дейкстры); начальную и конечную вершины выбирает пользователь. Редактор
/// графа (пресеты, применение матрицы, импорт/экспорт, редактирование) — общие маршруты
/// задания 1 в GraphEndpoints: путь ищется по тому же графу.
/// </summary>
public static class SpEndpoints
{
    public static void MapSpEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // Пошаговый поиск кратчайшего пути: Дейкстра от вершины FromId к вершине ToId.
        api.MapPost("/shortest-path/run", (SpRunRequest req) =>
        {
            try
            {
                var g = DtoMapper.FromStateDto(req.Graph);
                var steps = ShortestPath.BuildSteps(g, req.FromId, req.ToId);
                return Results.Ok(SpDtoMapper.ToResponse(steps));
            }
            catch (GraphFormatException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });
    }
}
