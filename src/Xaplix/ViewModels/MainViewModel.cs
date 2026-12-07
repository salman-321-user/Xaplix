using System.Collections.ObjectModel;
using System.Windows.Input;
using Xaplix.Core;
using Xaplix.Helpers;
using Xaplix.Models;

namespace Xaplix.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private NavItem? _selectedNavItem;
    private object? _currentPage;
    private string _currentTitle = string.Empty;
    private bool _windowVisible = true;

    public bool IsWindowVisible => _windowVisible;

    public MainViewModel()
    {
        IsAdmin = AdminHelper.IsAdministrator();

        Cleaner = new CleanerViewModel(IsAdmin);
        DiskSpace = new DiskSpaceViewModel();
        Startup = new StartupViewModel();
        Processes = new ProcessesViewModel();
        Security = new SecurityViewModel();
        Memory = new MemoryViewModel();
        Apps = new AppsViewModel();
        Settings = new SettingsViewModel();
        History = new HistoryViewModel();
        Dashboard = new DashboardViewModel(this);

        NavItems = new ObservableCollection<NavItem>
        {
            new("Dashboard", "Icon.Dashboard", Dashboard),
            new("Junk Cleaner", "Icon.Cleaner", Cleaner),
            new("Disk Space", "Icon.Drive", DiskSpace),
            new("RAM Booster", "Icon.Ram", Memory),
            new("Startup Apps", "Icon.Startup", Startup),
            new("Installed Apps", "Icon.Apps", Apps),
            new("Processes", "Icon.Processes", Processes),
            new("Security", "Icon.Security", Security),
        };

        RestartAsAdminCommand = new RelayCommand(AdminHelper.RestartAsAdministrator, () => !IsAdmin);
        OpenSettingsCommand = new RelayCommand(() => ShowPage(Settings, "Settings"));
        OpenHistoryCommand = new RelayCommand(() => ShowPage(History, "History"));
        SelectedNavItem = NavItems[0];
    }

    public DashboardViewModel Dashboard { get; }
    public CleanerViewModel Cleaner { get; }
    public DiskSpaceViewModel DiskSpace { get; }
    public StartupViewModel Startup { get; }
    public ProcessesViewModel Processes { get; }
    public SecurityViewModel Security { get; }
    public MemoryViewModel Memory { get; }
    public AppsViewModel Apps { get; }
    public SettingsViewModel Settings { get; }
    public HistoryViewModel History { get; }

    public ObservableCollection<NavItem> NavItems { get; }

    public ICommand OpenSettingsCommand { get; }
    public ICommand OpenHistoryCommand { get; }

    public NavItem? SelectedNavItem
    {
        get => _selectedNavItem;
        set
        {
            if (SetProperty(ref _selectedNavItem, value) && value is not null)
            {
                ShowPage(value.ViewModel, value.Title);
            }
        }
    }

    /// <summary>The page on screen: a sidebar page, or Settings / History from the title bar.</summary>
    public object? CurrentPage
    {
        get => _currentPage;
        private set => SetProperty(ref _currentPage, value);
    }

    public string CurrentTitle
    {
        get => _currentTitle;
        private set => SetProperty(ref _currentTitle, value);
    }

    private void ShowPage(object page, string title)
    {
        if (ReferenceEquals(page, _currentPage))
        {
            return;
        }

        (_currentPage as IActivatable)?.OnDeactivated();
        CurrentPage = page;
        CurrentTitle = title;

        // Settings and History are not in the sidebar, so nothing there is highlighted for them.
        if (_selectedNavItem is not null && !ReferenceEquals(_selectedNavItem.ViewModel, page))
        {
            _selectedNavItem = null;
            OnPropertyChanged(nameof(SelectedNavItem));
        }

        (page as IActivatable)?.OnActivated();
        Dashboard.SetLiveUpdates(_windowVisible && ReferenceEquals(page, Dashboard));
    }

    /// <summary>Called by the window when it is minimised, hidden to the tray or shown again.</summary>
    public void SetWindowVisible(bool visible)
    {
        _windowVisible = visible;
        Dashboard.SetLiveUpdates(visible && ReferenceEquals(_currentPage, Dashboard));
    }

    public bool IsAdmin { get; }

    public string AdminStatusText => IsAdmin ? "Administrator mode" : "Standard mode";

    public string AdminHintText => IsAdmin
        ? "Full access to system cleaning."
        : "Some system items need administrator rights.";

    public ICommand RestartAsAdminCommand { get; }

    public void NavigateTo(object viewModel)
    {
        var item = NavItems.FirstOrDefault(n => ReferenceEquals(n.ViewModel, viewModel));
        if (item is not null)
        {
            SelectedNavItem = item;
        }
        else if (ReferenceEquals(viewModel, Settings))
        {
            OpenSettingsCommand.Execute(null);
        }
        else if (ReferenceEquals(viewModel, History))
        {
            OpenHistoryCommand.Execute(null);
        }
    }
}
