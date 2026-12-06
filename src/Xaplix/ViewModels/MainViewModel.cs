using System.Collections.ObjectModel;
using System.Windows.Input;
using Xaplix.Core;
using Xaplix.Helpers;
using Xaplix.Models;

namespace Xaplix.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private NavItem? _selectedNavItem;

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
            if (SetProperty(ref _selectedNavItem, value) && value?.ViewModel is IActivatable page)
            {
                page.OnActivated();
            }
        }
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
    }
}
