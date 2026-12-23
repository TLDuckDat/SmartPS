using System.Collections.ObjectModel;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using SmartPS.Models.Parking;
using SmartPS.Models.Reports;
using System.Windows.Threading;
using SmartPS.Services.Localization;
using SmartPS.Services.Logging;
using SmartPS.Services.Pricing;
using SmartPS.Services.Reports;
using SmartPS.ViewModels.Reports;

namespace SmartPS.ViewModels.Overview;

public class OverviewViewModel : ViewModelBase
{
    private const int RecentSessionCount = 15;

    private readonly IReportService _reportService;
    private readonly ILocalizationService _localization;
    private CancellationTokenSource? _loadCts;
    private bool _hasLoadedOnce;

    private int _totalParkedVehicles;
    public int TotalParkedVehicles
    {
        get => _totalParkedVehicles;
        set => SetProperty(ref _totalParkedVehicles, value);
    }

    private int _totalSlots;
    public int TotalSlots
    {
        get => _totalSlots;
        set => SetProperty(ref _totalSlots, value);
    }

    private int _availableSlots;
    public int AvailableSlots
    {
        get => _availableSlots;
        set => SetProperty(ref _availableSlots, value);
    }

    private int _maintenanceSlots;
    public int MaintenanceSlots
    {
        get => _maintenanceSlots;
        set
        {
            if (SetProperty(ref _maintenanceSlots, value))
            {
                OnPropertyChanged(nameof(HasMaintenanceSlots));
            }
        }
    }

    public bool HasMaintenanceSlots => MaintenanceSlots > 0;

    private double _occupancyRate;
    public double OccupancyRate
    {
        get => _occupancyRate;
        set
        {
            if (SetProperty(ref _occupancyRate, value))
            {
                OnPropertyChanged(nameof(OccupancyRateFormatted));
                OnPropertyChanged(nameof(OccupancyRateValue));
            }
        }
    }
    public string OccupancyRateFormatted => ReportFormat.Percent(OccupancyRate);
    public string OccupancyRateValue => OccupancyRate.ToString("0.#", ReportFormat.DisplayNumbers);

    private int _todayCheckIns;
    public int TodayCheckIns
    {
        get => _todayCheckIns;
        set => SetProperty(ref _todayCheckIns, value);
    }

    private int _todayCheckOuts;
    public int TodayCheckOuts
    {
        get => _todayCheckOuts;
        set => SetProperty(ref _todayCheckOuts, value);
    }

    private decimal _todayRevenue;
    public decimal TodayRevenue
    {
        get => _todayRevenue;
        set
        {
            if (SetProperty(ref _todayRevenue, value))
            {
                OnPropertyChanged(nameof(TodayRevenueFormatted));
                OnPropertyChanged(nameof(TodayRevenueAmount));
            }
        }
    }
    public string TodayRevenueFormatted => ReportFormat.Currency(TodayRevenue);
    public string TodayRevenueAmount => ShowsVnd ? TodayRevenue.ToString("#,##0", ReportFormat.VietnameseNumbers) : Money.Format(TodayRevenue);
    public string TodayRevenueUnit => ShowsVnd ? " ₫" : string.Empty;
    private static bool ShowsVnd => Money.CurrentCode == "VND";

    private int _residentParkedCount;
    public int ResidentParkedCount
    {
        get => _residentParkedCount;
        set => SetProperty(ref _residentParkedCount, value);
    }

    private int _monthlyParkedCount;
    public int MonthlyParkedCount
    {
        get => _monthlyParkedCount;
        set => SetProperty(ref _monthlyParkedCount, value);
    }

    private int _visitorParkedCount;
    public int VisitorParkedCount
    {
        get => _visitorParkedCount;
        set => SetProperty(ref _visitorParkedCount, value);
    }

    // Khối "Cần xử lý hôm nay"
    private int _expiringTickets15Days;
    public int ExpiringTickets15Days
    {
        get => _expiringTickets15Days;
        private set => SetProperty(ref _expiringTickets15Days, value);
    }

    private int _overstayVehiclesCount;
    public int OverstayVehiclesCount
    {
        get => _overstayVehiclesCount;
        private set => SetProperty(ref _overstayVehiclesCount, value);
    }

    private int _activeIncidentsCount;
    public int ActiveIncidentsCount
    {
        get => _activeIncidentsCount;
        private set => SetProperty(ref _activeIncidentsCount, value);
    }

    private bool _isLoading;
    public bool IsLoading
    {
        get => _isLoading;
        set => SetProperty(ref _isLoading, value);
    }

    private string? _errorMessage;
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrEmpty(_errorMessage);

    private string? _staleWarningMessage;
    public string? StaleWarningMessage
    {
        get => _staleWarningMessage;
        private set
        {
            if (SetProperty(ref _staleWarningMessage, value))
            {
                OnPropertyChanged(nameof(HasStaleWarning));
            }
        }
    }

    public bool HasStaleWarning => !string.IsNullOrEmpty(_staleWarningMessage);

    private DateTime? _lastUpdatedLocal;
    public string LastUpdatedText => _lastUpdatedLocal is null
        ? string.Empty
        : _lastUpdatedLocal.Value.ToString("HH:mm");

    public ObservableCollection<VehicleTypeCount> ParkedByVehicleType { get; } = new();

    private ISeries[] _parkedSeries = Array.Empty<ISeries>();
    public ISeries[] ParkedSeries { get => _parkedSeries; private set => SetProperty(ref _parkedSeries, value); }

    private Axis[] _parkedXAxes = Array.Empty<Axis>();
    public Axis[] ParkedXAxes { get => _parkedXAxes; private set => SetProperty(ref _parkedXAxes, value); }

    private Axis[] _parkedYAxes = Array.Empty<Axis>();
    public Axis[] ParkedYAxes { get => _parkedYAxes; private set => SetProperty(ref _parkedYAxes, value); }

    // Biểu đồ Donut nhóm khách
    private ISeries[] _groupPieSeries = Array.Empty<ISeries>();
    public ISeries[] GroupPieSeries { get => _groupPieSeries; private set => SetProperty(ref _groupPieSeries, value); }

    public bool HasParkedGroups => ResidentParkedCount + MonthlyParkedCount + VisitorParkedCount > 0;

    // Biểu đồ lưu lượng theo giờ hôm nay & doanh thu 7 ngày
    private ISeries[] _hourlySeries = Array.Empty<ISeries>();
    public ISeries[] HourlySeries { get => _hourlySeries; private set => SetProperty(ref _hourlySeries, value); }

    private Axis[] _hourlyXAxes = Array.Empty<Axis>();
    public Axis[] HourlyXAxes { get => _hourlyXAxes; private set => SetProperty(ref _hourlyXAxes, value); }

    private Axis[] _hourlyYAxes = Array.Empty<Axis>();
    public Axis[] HourlyYAxes { get => _hourlyYAxes; private set => SetProperty(ref _hourlyYAxes, value); }

    private ISeries[] _revenue7DaysSeries = Array.Empty<ISeries>();
    public ISeries[] Revenue7DaysSeries { get => _revenue7DaysSeries; private set => SetProperty(ref _revenue7DaysSeries, value); }

    private Axis[] _revenue7DaysXAxes = Array.Empty<Axis>();
    public Axis[] Revenue7DaysXAxes { get => _revenue7DaysXAxes; private set => SetProperty(ref _revenue7DaysXAxes, value); }

    private Axis[] _revenue7DaysYAxes = Array.Empty<Axis>();
    public Axis[] Revenue7DaysYAxes { get => _revenue7DaysYAxes; private set => SetProperty(ref _revenue7DaysYAxes, value); }

    public ObservableCollection<RecentSessionItem> RecentSessions { get; } = new();

    public bool HasParkedByVehicleType => ParkedByVehicleType.Any(x => x.Count > 0);
    public bool HasRecentSessions => RecentSessions.Count > 0;

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand DismissBannerCommand { get; }

    public OverviewViewModel(IReportService reportService, ILocalizationService localization, IParkingFeeEstimator? feeEstimator = null)
    {
        _reportService = reportService ?? throw new ArgumentNullException(nameof(reportService));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _feeEstimator = feeEstimator;
        RefreshCommand = new AsyncRelayCommand(LoadDataAsync);
        DismissBannerCommand = new RelayCommand(_ =>
        {
            ErrorMessage = null;
            StaleWarningMessage = null;
        });

        ParkedByVehicleType.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasParkedByVehicleType));
        RecentSessions.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasRecentSessions));
    }

    // ---------------- Phí tạm tính realtime cho xe đang trong bãi ----------------
    private static readonly TimeSpan LiveFeeInterval = TimeSpan.FromSeconds(30);
    private readonly IParkingFeeEstimator? _feeEstimator;
    private IReadOnlyDictionary<int, PricingContext> _pricingContexts = new Dictionary<int, PricingContext>();
    private DispatcherTimer? _liveFeeTimer;

    public void StartLiveFees()
    {
        if (_feeEstimator is null || _liveFeeTimer is not null) return;
        _liveFeeTimer = new DispatcherTimer { Interval = LiveFeeInterval };
        _liveFeeTimer.Tick += (_, _) => RefreshEstimatedFees();
        _liveFeeTimer.Start();
        RefreshEstimatedFees();
    }

    public void StopLiveFees()
    {
        _liveFeeTimer?.Stop();
        _liveFeeTimer = null;
    }

    public void RefreshEstimatedFees()
    {
        if (_feeEstimator is null) return;
        var nowUtc = DateTime.UtcNow;
        foreach (var item in RecentSessions)
        {
            if (!item.IsActive || !_pricingContexts.TryGetValue(item.Session.SessionId, out var context))
            {
                item.UpdateEstimate(null);
                continue;
            }

            try
            {
                item.UpdateEstimate(_feeEstimator.Estimate(item.Session, context, nowUtc));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[OverviewViewModel LiveFee]: {ex.Message}");
                item.UpdateEstimate(null);
            }
        }
    }

    private async Task LoadPricingContextsAsync(IReadOnlyList<ParkingSession> sessions)
    {
        if (_feeEstimator is null) return;
        try
        {
            _pricingContexts = await _feeEstimator.ResolveContextsAsync(sessions);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[OverviewViewModel PricingContexts]: {ex.Message}");
            _pricingContexts = new Dictionary<int, PricingContext>();
        }
    }

    public async Task LoadDataAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        try
        {
            IsLoading = true;
            ErrorMessage = null;
            StaleWarningMessage = null;

            var snapshotTask = _reportService.GetOverviewSnapshotAsync(ct);
            var recentTask = _reportService.GetRecentSessionsAsync(RecentSessionCount, ct);
            var trendsTask = LoadTrendsSafeAsync(ct);

            await Task.WhenAll(snapshotTask, recentTask, trendsTask);
            ct.ThrowIfCancellationRequested();

            var snapshot = snapshotTask.Result;
            var recent = recentTask.Result;
            var trends = trendsTask.Result;

            TotalParkedVehicles = snapshot.OccupiedNow;
            TotalSlots = snapshot.TotalSlots;
            AvailableSlots = snapshot.AvailableSlots;
            MaintenanceSlots = snapshot.MaintenanceSlots;
            OccupancyRate = snapshot.OccupancyPercent;
            TodayCheckIns = snapshot.TodayCheckIns;
            TodayCheckOuts = snapshot.TodayCheckOuts;
            TodayRevenue = snapshot.TodayNetRevenue;
            ResidentParkedCount = snapshot.ParkedResidents;
            MonthlyParkedCount = snapshot.ParkedMonthlyPass;
            VisitorParkedCount = snapshot.ParkedVisitors;
            OnPropertyChanged(nameof(HasParkedGroups));

            ParkedByVehicleType.Clear();
            foreach (var item in snapshot.ParkedByVehicleType)
            {
                ParkedByVehicleType.Add(item);
            }
            OnPropertyChanged(nameof(HasParkedByVehicleType));

            var parkedItems = ParkedByVehicleType.Select(t => t with { Name = VehicleTypeLabels.Display(t.Name) }).ToList();
            var maxCount = parkedItems.Count > 0 ? parkedItems.Max(x => x.Count) : 0;
            ParkedSeries = LiveChartsSeriesFactory.CreateParkedByVehicleType(
                parkedItems, _localization.GetString("Str_Ov_ParkedByVehicleType"));
            ParkedXAxes = parkedItems.Count == 0 ? Array.Empty<Axis>() : LiveChartsSeriesFactory.CreateParkedCategoryAxes(parkedItems);
            ParkedYAxes = parkedItems.Count == 0 ? Array.Empty<Axis>() : LiveChartsSeriesFactory.CreateParkedValueAxes(maxCount);

            GroupPieSeries = LiveChartsSeriesFactory.CreateOverviewGroupDonut(
                snapshot.ParkedResidents, _localization.GetString("Str_Rpt_Group_Resident"),
                snapshot.ParkedMonthlyPass, _localization.GetString("Str_Rpt_Group_MonthlyPass"),
                snapshot.ParkedVisitors, _localization.GetString("Str_Rpt_Group_Visitor"));

            ApplyTrends(trends);

            await LoadPricingContextsAsync(recent);
            ct.ThrowIfCancellationRequested();

            RecentSessions.Clear();
            foreach (var session in recent)
            {
                RecentSessions.Add(new RecentSessionItem(session));
            }
            RefreshEstimatedFees();

            _hasLoadedOnce = true;
            _lastUpdatedLocal = DateTime.Now;
            OnPropertyChanged(nameof(LastUpdatedText));
            ErrorMessage = null;
            StaleWarningMessage = null;
            OnPropertyChanged(nameof(TodayRevenueFormatted));
            OnPropertyChanged(nameof(TodayRevenueAmount));
            OnPropertyChanged(nameof(TodayRevenueUnit));
            OnPropertyChanged(nameof(OccupancyRateFormatted));
            OnPropertyChanged(nameof(OccupancyRateValue));
        }
        catch (OperationCanceledException)
        {
            // Bỏ qua khi người dùng bấm làm mới liên tiếp hoặc rời màn hình
        }
        catch (Exception ex)
        {
            ErrorLog.Error("OverviewViewModel.LoadDataAsync", ex);
            if (_hasLoadedOnce && _lastUpdatedLocal is not null)
            {
                ErrorMessage = null;
                StaleWarningMessage = AppText.Get("Msg_Ov_StaleData", _lastUpdatedLocal.Value);
            }
            else
            {
                ErrorMessage = _localization.GetString(ReportTextKeys.MsgOvLoadError);
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task<OverviewTrends> LoadTrendsSafeAsync(CancellationToken ct)
    {
        try
        {
            return await _reportService.GetOverviewTrendsAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ErrorLog.Error("OverviewViewModel.LoadTrendsSafeAsync", ex);
            return OverviewTrends.Empty;
        }
    }

    private void ApplyTrends(OverviewTrends trends)
    {
        ExpiringTickets15Days = trends.ExpiringTickets15Days;
        OverstayVehiclesCount = trends.OverstayVehiclesCount;
        ActiveIncidentsCount = trends.ActiveIncidentsCount;

        if (trends.HourlyTrafficToday.Count > 0)
        {
            var maxHourly = trends.HourlyTrafficToday.Max(p => Math.Max(p.CheckIns, p.CheckOuts));
            HourlySeries = LiveChartsSeriesFactory.CreateOverviewHourlyTraffic(
                trends.HourlyTrafficToday,
                _localization.GetString("Str_Rpt_Series_CheckIns"),
                _localization.GetString("Str_Rpt_Series_CheckOuts"));
            HourlyXAxes = LiveChartsSeriesFactory.CreateOverviewHourlyXAxes(trends.HourlyTrafficToday);
            HourlyYAxes = LiveChartsSeriesFactory.CreateParkedValueAxes(maxHourly);
        }
        else
        {
            HourlySeries = Array.Empty<ISeries>();
            HourlyXAxes = Array.Empty<Axis>();
            HourlyYAxes = Array.Empty<Axis>();
        }

        if (trends.RevenueLast7Days.Count > 0)
        {
            Revenue7DaysSeries = LiveChartsSeriesFactory.CreateOverviewRevenue7Days(
                trends.RevenueLast7Days,
                _localization.GetString("Str_Rpt_Series_NetRevenue"));
            Revenue7DaysXAxes = LiveChartsSeriesFactory.CreateOverviewRevenue7DaysXAxes(trends.RevenueLast7Days);
            Revenue7DaysYAxes = LiveChartsSeriesFactory.CreateValueAxes(currency: true);
        }
        else
        {
            Revenue7DaysSeries = Array.Empty<ISeries>();
            Revenue7DaysXAxes = Array.Empty<Axis>();
            Revenue7DaysYAxes = Array.Empty<Axis>();
        }
    }
}
