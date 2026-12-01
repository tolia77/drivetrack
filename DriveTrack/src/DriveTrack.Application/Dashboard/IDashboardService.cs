namespace DriveTrack.Application.Dashboard;

public interface IDashboardService
{
    Task<DashboardView> GetAsync(CancellationToken cancellationToken);
}
