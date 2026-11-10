using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Tiger;
using Tiger.Schema.Activity;
namespace Charm;

public partial class ActivityView : UserControl
{
    private IActivity _activity;

    public ActivityView()
    {
        InitializeComponent();
    }

    public async Task LoadActivity(FileHash hash)
    {
        MainWindow.Progress.SetProgressStages(new List<string>
        {
            "Loading Activity Tag",
            "Loading Static Map UI",
            "Loading Map Resources UI",
            "Loading Dialogue UI",
            "Loading Directive UI",
            "Loading Music UI",
            "Loading Cinematics UI",
        });
        MapControl.Visibility = Visibility.Hidden;
        _activity = null;
        await Task.Run(() =>
        {
            _activity = FileResourcer.Get().GetFileInterface<IActivity>(hash);
        });
        MainWindow.Progress.CompleteStage();
        await Task.Run(() =>
        {
            Dispatcher.Invoke(() =>
            {
                MapControl.LoadUI(_activity);
            });
            MainWindow.Progress.CompleteStage();
            Dispatcher.Invoke(() =>
            {
                MapEntityControl.LoadUI(_activity);
            });
            MainWindow.Progress.CompleteStage();
            Dispatcher.Invoke(() =>
            {
                DialogueControl.LoadUI(_activity.FileHash);
            });
            MainWindow.Progress.CompleteStage();
            Dispatcher.Invoke(() =>
            {
                DirectiveControl.LoadUI(_activity.FileHash);
            });
            MainWindow.Progress.CompleteStage();
            Dispatcher.Invoke(() =>
            {
                MusicControl.LoadUI(_activity.FileHash);
            });
            MainWindow.Progress.CompleteStage();

            var cinematics = _activity.EnumerateCinematics().ToList();
            Dispatcher.Invoke(() =>
            {
                CinematicControl.LoadUI(cinematics);
            });
            MainWindow.Progress.CompleteStage();
        });

        MapControl.Visibility = Visibility.Visible;
    }

    public void Dispose()
    {
        MapControl.Dispose();
        MapEntityControl.Dispose();
        CinematicControl.Dispose();
        MusicControl.TagList.TagView.MusicControl.WemsControl.MusicPlayer.Dispose();
    }
}
