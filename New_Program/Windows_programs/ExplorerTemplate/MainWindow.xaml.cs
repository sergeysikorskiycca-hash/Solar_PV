using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace ExplorerTemplate;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<ProjectEntry> _entries = new();

    public MainWindow()
    {
        InitializeComponent();
        ProjectList.ItemsSource = _entries;
        ShowProjectRoot();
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

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        ShowProjectRoot();
        StatusText.Text = "Содержимое обновлено.";
    }

    private void NewFile_Click(object sender, RoutedEventArgs e) =>
        StatusText.Text = "Здесь подключается создание нового файла.";

    private void Updates_Click(object sender, RoutedEventArgs e)
    {
        var window = new UpdateWindow { Owner = this };
        window.ShowDialog();
    }

    private sealed record ProjectEntry(string Name, string Type, string Modified, string Description);
}
