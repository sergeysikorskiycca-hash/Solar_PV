using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.IO.Compression;
using System.Windows.Markup;

namespace ExplorerTemplate;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<ProjectEntry> _entries = new();

    public MainWindow()
    {
        LoadWorkspaceBackground();
        InitializeComponent();
        ProjectList.ItemsSource = _entries;
        ShowProjectRoot();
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

    private void ShowProjectRoot()
    {
        _entries.Clear();
        _entries.Add(new ProjectEntry("Решение", "Папка", "Сегодня", "Основная структура проекта"));
        _entries.Add(new ProjectEntry("Исходный код", "Папка", "Сегодня", "Файлы программы"));
        _entries.Add(new ProjectEntry("Ресурсы", "Папка", "Сегодня", "Изображения и другие ресурсы"));
        _entries.Add(new ProjectEntry("Документация", "Папка", "Сегодня", "Описание и инструкции"));
        _entries.Add(new ProjectEntry("Настройки", "Папка", "Сегодня", "Конфигурация проекта"));
        ItemsCountText.Text = $"Элементов: {_entries.Count}";
    }

    private void ProjectTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not TreeViewItem item)
            return;
        string path = item.Tag?.ToString() ?? item.Header?.ToString() ?? "Проект";
        AddressBox.Text = path;
        StatusText.Text = $"Открыт раздел: {item.Header}";
        ShowProjectRoot();
    }

    private void Back_Click(object sender, RoutedEventArgs e) =>
        StatusText.Text = "Добавьте сюда историю переходов для кнопки «Назад».";

    private void Forward_Click(object sender, RoutedEventArgs e) =>
        StatusText.Text = "Добавьте сюда историю переходов для кнопки «Вперёд».";

    private void Up_Click(object sender, RoutedEventArgs e)
    {
        AddressBox.Text = "Проект";
        ShowProjectRoot();
        StatusText.Text = "Переход к корню проекта.";
    }

    private void NewFile_Click(object sender, RoutedEventArgs e) =>
        StatusText.Text = "Здесь подключается создание нового файла.";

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

    private sealed record ProjectEntry(string Name, string Type, string Modified, string Description);
}
