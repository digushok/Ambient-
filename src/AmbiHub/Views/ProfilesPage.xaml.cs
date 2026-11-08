using System.Windows;
using System.Windows.Controls;
using AmbiHub.Core;

namespace AmbiHub.Views;

public partial class ProfilesPage : UserControl
{
    private Profile? Current => List.SelectedItem as Profile;

    public ProfilesPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (List.SelectedItem == null) List.SelectedItem = App.Profiles.Active ?? App.Settings.Profiles.FirstOrDefault();
            UpdateDetails();
        };
        App.Profiles.ActiveChanged += UpdateDetails;
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateDetails();

    private void UpdateDetails()
    {
        var p = Current;
        Details.Visibility = p == null ? Visibility.Collapsed : Visibility.Visible;
        // Внутренние элементы привязаны к профилю, переключатель автопрофилей — к общей модели.
        ((FrameworkElement)Details.Children[0]).DataContext = p;
        if (p == null) return;
        var notes = new List<string>();
        if (p.Id == App.Settings.ActiveProfileId) notes.Add("Активный профиль");
        if (p.Id == App.Settings.DefaultProfileId) notes.Add("основной");
        if (p.Devices.Count == 0) notes.Add("настройки ещё не сохранены");
        ActiveText.Text = notes.Count == 0 ? "Профиль" : string.Join(" · ", notes);
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var p = new Profile { Name = $"Профиль {App.Settings.Profiles.Count + 1}" };
        App.Profiles.SaveCurrentTo(p);
        App.Settings.Profiles.Add(p);
        List.SelectedItem = p;
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        var p = Current;
        if (p == null || App.Settings.Profiles.Count <= 1) return;
        if (System.Windows.MessageBox.Show($"Удалить профиль «{p.Name}»?", "AmbiHub", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        App.Settings.Profiles.Remove(p);
        if (App.Settings.DefaultProfileId == p.Id) App.Settings.DefaultProfileId = App.Settings.Profiles[0].Id;
        if (App.Settings.ActiveProfileId == p.Id) App.Profiles.Apply(App.Settings.Profiles[0]);
        List.SelectedItem = App.Settings.Profiles[0];
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (Current != null) App.Profiles.SwitchTo(Current);
        UpdateDetails();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        App.Profiles.SaveCurrentTo(Current);
        UpdateDetails();
    }

    private void Default_Click(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        App.Settings.DefaultProfileId = Current.Id;
        UpdateDetails();
    }
}
