using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Arithmic;
using Charm.Shared;
using Tiger;
using Tiger.Exporters;
using Tiger.Schema.Activity;

namespace Charm;

public partial class ActivityCinematicView : UserControl
{
    private Cinematic? _current;
    private int _loadId;
    private bool _exporting;

    private IRenderer? _renderer;
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private bool _updatingSlider;

    public ActivityCinematicView()
    {
        InitializeComponent();
        _previewTimer.Tick += (_, _) => UpdatePreviewControls();
    }

    public void LoadUI(List<CinematicReference> cinematics)
    {
        _current = null;
        PreviewButton.Visibility = IRenderer.CanUseRenderer() ? Visibility.Visible : Visibility.Collapsed;

        CinematicList.ItemsSource = cinematics.Select(x => new CinematicItem
        {
            Name = x.Name,
            Entity = x.Entity,
            Transform = x.Transform
        }).ToList();

        ActorList.ItemsSource = null;
        NoCinematicsText.Visibility = cinematics.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DetailsGrid.Visibility = Visibility.Collapsed;
    }

    private async void CinematicItem_Checked(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CinematicItem item)
            return;

        MainWindow.Progress.SetProgressStage($"Loading Cinematic {item.Name}");

        int loadId = ++_loadId;
        _current = null;

        ExportButton.IsEnabled = false;
        PreviewButton.IsEnabled = false;

        DetailsGrid.Visibility = Visibility.Visible;
        DetailsTitle.Text = item.Name;
        ActorList.ItemsSource = null;

        Cinematic? cinematic = null;
        try
        {
            cinematic = await Task.Run(() => Cinematic.Load(item.Entity, item.Name, item.Transform));
        }
        catch (Exception ex)
        {
            Log.Error($"Couldnt load cinematic {item.Entity}: {ex}");
        }

        // another cinematic was picked while this one loaded
        if (loadId != _loadId)
        {
            MainWindow.Progress.CompleteStage();
            return;
        }

        if (cinematic is null)
        {
            DetailsInfo.Text = "This cinematic could not be read, probably a prerendered one.";
            MainWindow.Progress.CompleteStage();
            return;
        }

        _current = cinematic;
        int actors = cinematic.Scenes.SelectMany(x => x.Actors).Where(x => !x.IsCamera).Select(x => x.ActorHash).Distinct().Count();
        DetailsInfo.Text = $"{cinematic.Scenes.Count} scenes, {FormatTime(cinematic.Seconds)}";

        ActorList.ItemsSource = cinematic.Scenes.SelectMany(x => x.Actors).GroupBy(x => x.ModelEntity?.ToString() ?? $"actor {x.ActorHash:X8}").Select(group =>
        {
            var actorHashes = group.Select(x => x.ActorHash).Distinct().ToList();
            var sources = group.Select(x => x.AnimationEntity).OfType<FileHash>().ToHashSet();
            var clips = sources.SelectMany(x => cinematic.EntityClips.GetValueOrDefault(x) ?? new()).DistinctBy(x => x.Hash).ToList();

            return new CinematicActorItem
            {
                Name = actorHashes.Count == 1 ? GlobalStrings.Get().GetString(actorHashes[0]) : $"{actorHashes.Count} actors",
                Hash = group.Select(x => x.ModelEntity).FirstOrDefault(x => x is not null)?.ToString() ?? "-",
                Type = group.Any(x => x.IsCamera) ? "Camera" : group.Any(x => x.Clip is not null) ? "Animated" : "Static",
                AnimationsCount = clips.Count
            };

        }).ToList();

        ExportButton.IsEnabled = !_exporting && cinematic.Scenes.Count > 0;
        PreviewButton.IsEnabled = cinematic.Scenes.Count > 0;

        MainWindow.Progress.CompleteStage();
    }

    private void PreviewButton_Click(object sender, RoutedEventArgs e)
    {
        Cinematic? cinematic = _current;
        if (cinematic is null || !IRenderer.CanUseRenderer())
            return;

        try
        {
            if (_renderer is null)
            {
                _renderer = IRenderer.CreateRenderer(nameof(ActivityCinematicView));
                RendererGrid.Children.Add((UserControl)_renderer);
            }

            RendererGrid.Visibility = Visibility.Visible;
            PreviewControls.Visibility = Visibility.Visible;

            _renderer.LoadCinematic(cinematic);

            _updatingSlider = true;
            PreviewSlider.Maximum = Math.Max(0.1, _renderer.CinematicDuration);
            PreviewSlider.Value = 0;
            _updatingSlider = false;

            PlayPauseText.Text = "PAUSE";
            _previewTimer.Start();
        }
        catch (Exception ex)
        {
            Log.Error($"Couldnt preview cinematic {cinematic.Hash}: {ex}");
        }
    }

    private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_renderer is null)
            return;

        _renderer.CinematicPlaying = !_renderer.CinematicPlaying;
        UpdatePreviewControls();
    }

    private void PreviewSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSlider || _renderer is null)
            return;

        _renderer.CinematicTime = e.NewValue;
    }

    private void UpdatePreviewControls()
    {
        if (_renderer is null)
            return;

        double time = _renderer.CinematicTime;
        PlayPauseText.Text = _renderer.CinematicPlaying ? "PAUSE" : "PLAY";
        PreviewTime.Text = $"{FormatTime(time)} / {FormatTime(_renderer.CinematicDuration)}";

        if (!PreviewSlider.IsMouseCaptureWithin)
        {
            _updatingSlider = true;
            PreviewSlider.Value = time;
            _updatingSlider = false;
        }
    }

    public void Dispose()
    {
        _previewTimer.Stop();
        if (_renderer is not null)
        {
            _renderer.StopCinematic();
            IRenderer.UnregisterRenderer(_renderer);
            _renderer = null;
        }
    }

    private async void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        Cinematic? cinematic = _current;
        if (cinematic is null || _exporting)
            return;

        MainWindow.Progress.SetProgressStage($"Exporting Cinematic {cinematic.Name}");

        if (_renderer is not null)
        {
            _renderer.CinematicPlaying = false;
            UpdatePreviewControls();
        }

        _exporting = true;
        ExportButton.IsEnabled = false;
        string savePath = "";
        string? error = null;
        try
        {
            savePath = await Task.Run(() => CinematicExporter.Export(cinematic));
        }
        catch (Exception ex)
        {
            Log.Error($"Couldnt export cinematic {cinematic.Hash}: {ex}");
            error = ex.Message;
        }

        _exporting = false;
        ExportButton.IsEnabled = _current is not null;

        MainWindow.Progress.CompleteStage();

        NotificationBanner notify = new()
        {
            Icon = error is null ? "☑️" : "⚠️",
            Title = error is null ? "Cinematic Export Complete" : "Cinematic Export Failed",
            Description = error is null ? $"Exported {cinematic.Name} to \"{savePath}\"" : error,
            Style = error is null ? NotificationBanner.PopupStyle.Information : NotificationBanner.PopupStyle.Warning
        };
        notify.Show();
    }

    private static string FormatTime(double seconds)
    {
        TimeSpan time = TimeSpan.FromSeconds(seconds);
        return time.ToString(@"m\:ss");
    }
}

public class CinematicItem
{
    public string Name { get; set; } = "";
    public FileHash Entity { get; set; } = null!;
    public Tiger.Schema.MapTransform Transform { get; set; }
    public string Hash => Entity.ToString();
}

public class CinematicActorItem
{
    public string Name { get; set; } = "";
    public string Hash { get; set; } = "";
    public string Type { get; set; } = "";
    public int AnimationsCount { get; set; }
}
