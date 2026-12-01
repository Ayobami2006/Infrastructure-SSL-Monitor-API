using InfraMonitorApi.Dtos;
using InfraMonitorApi.Models;

namespace InfraMonitorApi.Services;

public interface ITargetMonitorService
{
    Task<PingHistory> ProbeAndRecordTargetAsync(MonitorTarget target, CancellationToken cancellationToken = default);

    Task<SweepSummaryResponse> RunSweepAsync(CancellationToken cancellationToken = default);
}
