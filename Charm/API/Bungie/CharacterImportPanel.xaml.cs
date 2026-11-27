using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Arithmic;
using Charm.Bungie;

namespace Charm;

public partial class CharacterImportPanel : UserControl
{
    public event Action<BungieCharacter>? CharacterChosen;

    private CancellationTokenSource? _cts;

    public CharacterImportPanel()
    {
        InitializeComponent();
    }

    public void Open()
    {
        Visibility = Visibility.Visible;
        if (!BungieApi.HasApiKey)
            SetStatus("No Bungie API key available, characters can't be imported.");

        BungieNameBox.Focus();
    }

    public void Close()
    {
        _cts?.Cancel();
        Visibility = Visibility.Collapsed;
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (!BungieApi.TryParseBungieName(BungieNameBox.Text, out string name, out short code))
        {
            SetStatus("Please enter a full Bungie ID (Name#1234).");
            return;
        }

        if (!BungieApi.HasApiKey)
        {
            SetStatus("No Bungie API key available, characters can't be imported.");
            return;
        }

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        CharacterList.ItemsSource = null;
        SearchButton.IsEnabled = false;
        SetStatus($"Searching for {name}#{code}...");

        try
        {
            List<BungieMembership> memberships = await BungieApi.SearchPlayer(name, code, ct);
            if (memberships.Count == 0)
            {
                SetStatus($"No Destiny 2 account found for {name}#{code:D4}.");
                return;
            }

            List<BungieCharacter> characters = new();
            foreach (var membership in memberships)
            {
                characters.AddRange(await BungieApi.GetCharacters(membership, ct));
            }

            if (ct.IsCancellationRequested)
                return;

            if (characters.Count == 0)
            {
                SetStatus("No characters found. Profile may be private.");
                return;
            }

            CharacterList.ItemsSource = characters;
            SetStatus(null);
        }
        catch (OperationCanceledException) { }
        catch (BungieApiException ex)
        {
            SetStatus($"Bungie.net error: {ex.Message}");
            Log.Error($"Character import: Bungie API error {ex.ErrorCode}: {ex.Message}");
        }
        catch (Exception ex)
        {
            SetStatus($"Couldn't reach Bungie.net: {ex.Message}");
            Log.Error($"Character import failed: {ex}");
        }
        finally
        {
            SearchButton.IsEnabled = true;
        }
    }

    private void Character_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BungieCharacter character)
        {
            Close();
            CharacterChosen?.Invoke(character);
        }
    }

    private void BungieNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Search_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key is Key.Up or Key.Down)
        {
            e.Handled = true;
        }
    }

    private void SetStatus(string? text)
    {
        StatusText.Text = text ?? "";
        StatusText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    public bool ShouldImport(uint bucketHash) => DestinyBuckets.Categorize(bucketHash) switch
    {
        ImportSlotCategory.Armor => ImportArmorToggle.IsChecked == true,
        ImportSlotCategory.Weapons => ImportWeaponsToggle.IsChecked == true,
        ImportSlotCategory.Ghost => ImportGhostToggle.IsChecked == true,
        ImportSlotCategory.Ship => ImportShipToggle.IsChecked == true,
        ImportSlotCategory.Sparrow => ImportSparrowToggle.IsChecked == true,
        _ => false
    };

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Backdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => Close();
    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => e.Handled = true;
}
