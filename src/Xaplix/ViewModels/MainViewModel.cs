using System.Collections.ObjectModel;
using System.Windows.Input;
using Xaplix.Core;
using Xaplix.Helpers;
using Xaplix.Models;
using Xaplix.Services;

namespace Xaplix.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private NavItem? _selectedNavItem;
    private bool _windowVisible = true;

    public bool IsWindowVisible => _windowVisible;

    public MainViewModel()
    {
        IsAdmin = AdminHelper.IsAdministrator();

        Cleaner = new CleanerViewModel(IsAdmin);
        Startup = new StartupViewModel();
        Processes = new ProcessesViewModel();
        Security = new SecurityViewModel();
        Dashboard = new DashboardViewModel(this);

        NavItems = new ObservableCollection<NavItem>
        {
            new("Dashboard", "", Dashboard),
            new("Junk Cleaner", "", Cleaner),
            new("Startup Apps", "", Startup),
            new("Processes", "", Processes),
            new("Security", "", Security),
        };

        RestartAsAdminCommand = new RelayCommand(AdminHelper.RestartAsAdministrator, () => !IsAdmin);
        SelectedNavItem = NavItems[0];
    }

    public DashboardViewModel Dashboard { get; }
    public CleanerViewModel Cleaner { get; }
    public StartupViewModel Startup { get; }
    public ProcessesViewModel Processes { get; }
    public SecurityViewModel Security { get; }

    public ObservableCollection<NavItem> NavItems { get; }

    public NavItem? SelectedNavItem
    {
        get => _selectedNavItem;
        set
        {
            var previous = _selectedNavItem;
            if (!SetProperty(ref _selectedNavItem, value))
            {
                return;
            }

            (previous?.ViewModel as IActivatable)?.OnDeactivated();
            if (value?.ViewModel is IActivatable page)
            {
                page.OnActivated();
            }
        }
    }

    /// <summary>Called by the window when it is minimised or restored, so the live stats stop while nobody sees them.</summary>
    public void SetWindowVisible(bool visible)
    {
        _windowVisible = visible;
        Dashboard.SetLiveUpdates(visible && ReferenceEquals(_selectedNavItem?.ViewModel, Dashboard));
    }

    public bool IsAdmin { get; }

    public string AdminStatusText => IsAdmin ? "Administrator mode" : "Standard mode";

    public string AdminHintText => IsAdmin
        ? "Full access to system cleaning."
        : "Some system items need administrator rights.";

    public ICommand RestartAsAdminCommand { get; }

    // ---------- Graphics quality ----------

    private GraphicsMode _graphicsMode = Fx.Mode;

    /// <summary>What the graphics button shows, such as "Auto · High".</summary>
    public string GraphicsModeText => _graphicsMode == GraphicsMode.Auto
        ? $"Auto · {Fx.Describe(Fx.DetectedLevel)}"
        : _graphicsMode.ToString();

    public string GraphicsHint => _graphicsMode switch
    {
        GraphicsMode.Auto => Fx.DetectedReason,
        GraphicsMode.High => "All shadows and animations",
        GraphicsMode.Balanced => "Fewer effects, smoother on most PCs",
        _ => "Fastest: no effects or animations",
    };

    /// <summary>The choice differs from what is running, so a restart is needed to apply it.</summary>
    public bool GraphicsRestartNeeded => _graphicsMode != Fx.Mode;

    public ICommand CycleGraphicsCommand => _cycleGraphicsCommand ??= new RelayCommand(() =>
    {
        _graphicsMode = _graphicsMode switch
        {
            GraphicsMode.Auto => GraphicsMode.High,
            GraphicsMode.High => GraphicsMode.Balanced,
            GraphicsMode.Balanced => GraphicsMode.Low,
            _ => GraphicsMode.Auto,
        };

        var settings = SettingsService.Load();
        settings.GraphicsMode = _graphicsMode;
        SettingsService.Save(settings);

        OnPropertyChanged(nameof(GraphicsModeText));
        OnPropertyChanged(nameof(GraphicsHint));
        OnPropertyChanged(nameof(GraphicsRestartNeeded));
    });

    public ICommand RestartAppCommand => _restartAppCommand ??= new RelayCommand(() =>
    {
        if (Environment.ProcessPath is { } path)
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            System.Windows.Application.Current.Shutdown();
        }
    });

    private ICommand? _cycleGraphicsCommand;
    private ICommand? _restartAppCommand;

    public void NavigateTo(object viewModel)
    {
        var item = NavItems.FirstOrDefault(n => ReferenceEquals(n.ViewModel, viewModel));
        if (item is not null)
        {
            SelectedNavItem = item;
        }
    }
}
