using LabApp.Core.Graphs;
using LabApp.Core.Networks;

namespace LabApp.Api;

// ---------- Состояние сети (передаётся в каждом запросе редактора сети) ----------

/// <summary>Полное состояние транспортной сети: граф задания 1 (всегда ориентированный) + исток и сток.</summary>
public sealed record NetworkStateDto(GraphStateDto Graph, int SourceId, int SinkId);

/// <summary>Полный вид сети: состояние, текст матрицы пропускных способностей, матрица, предупреждения и сообщение.</summary>
public sealed record NetworkViewDto(
    NetworkStateDto Network,
    string MatrixText,
    AdjMatrixDto Adj,
    List<string> Warnings,
    string? Message,
    string? Type = null);

// ---------- Запросы ----------

public sealed record NetworkPresetRequest(string FileName);
public sealed record NetworkApplyRequest(string Text);
public sealed record NetworkImportRequest(string FileName, string Text);
public sealed record NetworkExportRequest(NetworkStateDto Network, string Format);
public sealed record NetworkViewRequest(NetworkStateDto Network);

/// <summary>Операция редактирования сети. Op — имя операции, остальные поля — её параметры.</summary>
public sealed record NetworkEditRequest(
    NetworkStateDto Network,
    string Op,
    int? Id,
    string? Name,
    double? X,
    double? Y,
    int? FromId,
    int? ToId,
    int? W);

/// <summary>Предпросмотр «висящей» части: какие узлы исчезнут при удалении «с потомками».</summary>
public sealed record NetworkCascadePreviewRequest(NetworkStateDto Network, string Kind, int Id);

/// <summary>Запуск поиска максимального потока (исток и сток берутся из состояния сети).</summary>
public sealed record NetworkFlowRequest(NetworkStateDto Network);

// ---------- Ответы ----------

public sealed record EdgeFlowDto(int EdgeId, int Flow);
public sealed record PathHopDto(int EdgeId, bool Forward);

/// <summary>Один шаг поиска максимального потока: полный снимок состояния для визуализации.</summary>
public sealed record FlowStepDto(
    int Index,
    string Kind,
    string Text,
    int? CurId,
    int? ActiveEdgeId,
    string? EdgeKind,
    List<int> Agenda,
    List<int> Visited,
    List<EdgeFlowDto> Flows,
    List<PathHopDto> Path,
    List<int> CutEdges,
    int FlowValue,
    int Phase);

public sealed record FlowResponse(List<FlowStepDto> Steps);

// ---------- Преобразования ----------

public static class NetworkDtoMapper
{
    /// <summary>Состояние сети → DTO.</summary>
    public static NetworkStateDto ToStateDto(NetworkState net) => new(
        DtoMapper.ToStateDto(net.Graph), net.SourceId, net.SinkId);

    /// <summary>DTO → состояние сети. Ошибки структуры сообщаются пользователю как есть.</summary>
    public static NetworkState FromStateDto(NetworkStateDto? dto)
    {
        if (dto == null || dto.Graph == null)
            throw new GraphFormatException("В запросе нет состояния сети.");
        var g = DtoMapper.FromStateDto(dto.Graph);
        var net = new NetworkState(g) { SourceId = dto.SourceId, SinkId = dto.SinkId };
        return net;
    }

    /// <summary>Полный вид сети: состояние + текст матрицы + матрица пропускных способностей.</summary>
    public static NetworkViewDto ToView(NetworkState net, string? message = null,
        List<string>? warnings = null, string? type = null) => new(
        ToStateDto(net),
        GraphMatrixIO.ToMatrixText(net.Graph),
        DtoMapper.ToDto(GraphMatrixIO.BuildAdjacency(net.Graph)),
        warnings ?? [],
        message,
        type);
}
