using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Xaplix.Core;
using Xaplix.Helpers;
using Xaplix.Models;
using Xaplix.Services;

namespace Xaplix.ViewModels;

public sealed class SecurityViewModel : ObservableObject, IActivatable
{
    private bool _scanned;
    private bool _isBusy;
    private string _busyText = string.Empty;
    private double _score;
    private Brush _scoreBrush = Palette.Neutral;
    private string _scoreLabel = "Not checked yet";
    private string _summary = "Press \"Scan again\" to check your security settings.";

    public SecurityViewModel()
    {
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        QuickScanCommand = new AsyncRelayCommand(() => RunActionAsync("defender:quickscan"), () => !IsBusy);
        UpdateDefinitionsCommand = new AsyncRelayCommand(() => RunActionAsync("defender:update"), () => !IsBusy);
        OpenWindowsSecurityCommand = new RelayCommand(() => ShellHelper.Open("windowsdefender:"));
    }

    public ObservableCollection<SecurityCheck> Checks { get; } = new();

    public AsyncRelayCommand ScanCommand { get; }
    public ICommand QuickScanCommand { get; }
    public ICommand UpdateDefinitionsCommand { get; }
    public ICommand OpenWindowsSecurityCommand { get; }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public string BusyText
    {
        get => _busyText;
        private set => SetProperty(ref _busyText, value);
    }

    public double Score
    {
        get => _score;
        private set => SetProperty(ref _score, value);
    }

    public Brush ScoreBrush
    {
        get => _scoreBrush;
        private set => SetProperty(ref _scoreBrush, value);
    }

    public string ScoreLabel
    {
        get => _scoreLabel;
        private set => SetProperty(ref _scoreLabel, value);
    }

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public void OnActivated()
    {
        if (!_scanned)
        {
            ScanCommand.Execute(null);
        }
    }

    private async Task ScanAsync()
    {
        IsBusy = true;
        BusyText = "Checking your security settings…";
        try
        {
            var results = await SecurityService.RunChecksAsync();

            Checks.Clear();
            foreach (var check in results)
            {
                if (check.ActionKey is { } key)
                {
                    check.ActionCommand = new AsyncRelayCommand(() => RunActionAsync(key), () => !IsBusy);
                }

                Checks.Add(check);
            }

            UpdateScore();
            _scanned = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void UpdateScore()
    {
        var known = Checks.Where(c => c.Status != CheckStatus.Unknown).ToList();
        if (known.Count == 0)
        {
            Score = 0;
            ScoreBrush = Palette.Neutral;
            ScoreLabel = "Status unknown";
            Summary = "Xaplix could not read your security settings.";
            return;
        }

        double points = known.Sum(c => c.Status switch
        {
            CheckStatus.Good => 1.0,
            CheckStatus.Warning => 0.5,
            _ => 0.0,
        });
        Score = Math.Round(points * 100 / known.Count);

        int problems = known.Count(c => c.Status is CheckStatus.Warning or CheckStatus.Bad);
        (ScoreLabel, ScoreBrush) = Score switch
        {
            >= 90 => ("Well protected", Palette.Good),
            >= 70 => ("Mostly protected", Palette.Warning),
            _ => ("Needs attention", Palette.Bad),
        };
        Summary = problems == 0
            ? "All checks passed. Nice work!"
            : $"{problems} item(s) need your attention. Use the buttons below to fix them.";
    }

    private async Task RunActionAsync(string key)
    {
        int colon = key.IndexOf(':');
        var kind = colon > 0 ? key[..colon] : key;
        var value = colon > 0 ? key[(colon + 1)..] : string.Empty;

        switch (kind)
        {
            case "open":
                ShellHelper.Open(value);
                return;

            case "fix" when value == "showext":
                SecurityService.ShowFileExtensions();
                MessageBox.Show("File extensions are now visible. Reopen File Explorer windows to see the change.",
                    "Xaplix", MessageBoxButton.OK, MessageBoxImage.Information);
                await ScanAsync();
                return;

            case "defender":
                await RunDefenderAsync(value);
                return;
        }
    }

    private async Task RunDefenderAsync(string command)
    {
        var (arguments, busyText, title, timeout) = command switch
        {
            "quickscan" => ("-Scan -ScanType 1", "Running a quick virus scan. This can take a few minutes…", "Quick scan", 60 * 60 * 1000),
            _ => ("-SignatureUpdate", "Updating virus definitions…", "Update definitions", 10 * 60 * 1000),
        };

        IsBusy = true;
        BusyText = busyText;
        string result;
        try
        {
            result = await SecurityService.RunDefenderAsync(arguments, timeout);
        }
        finally
        {
            IsBusy = false;
        }

        MessageBox.Show(result, $"Xaplix · {title}", MessageBoxButton.OK, MessageBoxImage.Information);
        await ScanAsync();
    }
}
