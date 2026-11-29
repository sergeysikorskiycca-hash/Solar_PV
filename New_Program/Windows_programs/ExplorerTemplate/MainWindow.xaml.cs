using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace ExplorerTemplate;

public partial class MainWindow : Window
{
    private readonly bool _isAdministratorMode;

    public MainWindow(bool isAdministratorMode = false)
    {
        _isAdministratorMode = isAdministratorMode;
        LoadWorkspaceBackground();
        InitializeComponent();
        StatusText.Text = UpdaterService.StorageModeMessage;
    }

    private void LoadWorkspaceBackground()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "WorkspaceBackground.xaml.gz.b64");
        var encoded = File.ReadAllText(path);
        using var compressed = new MemoryStream(Convert.FromBase64String(encoded));
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress, leaveOpen: false);
        using var reader = new StreamReader(gzip);
        var dictionary = (ResourceDictionary)XamlReader.Parse(reader.ReadToEnd());
        Resources.MergedDictionaries.Add(dictionary);
    }

    private void ProjectTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not TreeViewItem item)
            return;
        string path = item.Tag?.ToString() ?? item.Header?.ToString() ?? "Проект";
        AddressBox.Text = path;
        StatusText.Text = $"Открыт раздел: {item.Header}";
    }

    private void Back_Click(object sender, RoutedEventArgs e) =>
        StatusText.Text = "Добавьте сюда историю переходов для кнопки «Назад».";

    private void Forward_Click(object sender, RoutedEventArgs e) =>
        StatusText.Text = "Добавьте сюда историю переходов для кнопки «Вперёд».";

    private void Up_Click(object sender, RoutedEventArgs e)
    {
        AddressBox.Text = "Проект";
        StatusText.Text = "Переход к корню проекта.";
    }

    private void NewFile_Click(object sender, RoutedEventArgs e) =>
        StatusText.Text = "Здесь подключается создание нового файла.";

    private void HomeEnergy_Click(object sender, RoutedEventArgs e)
    {
        var window = new HomeEnergy.Views.HomeEnergyWindow(_isAdministratorMode) { Owner = this };
        window.ShowDialog();
    }

    private void Updates_Click(object sender, RoutedEventArgs e)
    {
        var window = new UpdateWindow { Owner = this };
        window.ShowDialog();
    }

    private void Administrator_Click(object sender, RoutedEventArgs e)
    {
        var window = new AdminLoginWindow { Owner = this };
        window.ShowDialog();
    }
}
