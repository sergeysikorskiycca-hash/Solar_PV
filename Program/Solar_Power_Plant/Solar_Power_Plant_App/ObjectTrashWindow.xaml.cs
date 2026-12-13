using System.Windows;

namespace SolarPowerPlant;

public partial class ObjectTrashWindow : Window
{
    private readonly ObjectTrashService _trash;

    internal ObjectTrashWindow(ObjectTrashService trash)
    {
        InitializeComponent();
        _trash = trash;
        RefreshItems();
    }

    private void RefreshItems()
    {
        var items = _trash.GetTrashedItems();
        TrashItems.ItemsSource = items;
        CountText.Text = items.Count == 0
            ? "Корзина пуста"
            : $"В корзине объектов: {items.Count}";
        EmptyTrashButton.IsEnabled = items.Count > 0;
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (TrashItems.SelectedItem is not TrashEntry item)
            return;

        try
        {
            _trash.Restore(item.Id);
            RefreshItems();
        }
        catch (Exception exception)
        {
            ShowError("Не удалось восстановить объект.", exception);
        }
    }

    private void DeletePermanently_Click(object sender, RoutedEventArgs e)
    {
        if (TrashItems.SelectedItem is not TrashEntry item)
            return;

        if (SystemDialog.Show(this, 
                $"Окончательно удалить объект «{item.DisplayName}»? Это действие нельзя отменить.",
                "Корзина объектов", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try
        {
            _trash.DeletePermanently(item.Id);
            RefreshItems();
        }
        catch (Exception exception)
        {
            ShowError("Не удалось окончательно удалить объект.", exception);
        }
    }

    private void EmptyTrash_Click(object sender, RoutedEventArgs e)
    {
        if (_trash.GetTrashedItems().Count == 0)
            return;

        if (SystemDialog.Show(this, 
                "Окончательно удалить все объекты из корзины? Это действие нельзя отменить.",
                "Очистка корзины", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try
        {
            _trash.EmptyTrash();
            RefreshItems();
        }
        catch (Exception exception)
        {
            ShowError("Не удалось очистить корзину.", exception);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ShowError(string message, Exception exception) =>
        SystemDialog.Show(this, message + Environment.NewLine + exception.Message,
            "Корзина объектов", MessageBoxButton.OK, MessageBoxImage.Error);
}
