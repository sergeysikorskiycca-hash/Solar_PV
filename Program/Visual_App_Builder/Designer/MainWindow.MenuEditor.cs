using System;
using System.Diagnostics;
using System.Windows;

namespace VisualAppBuilder
{
    public partial class MainWindow
    {
        private void AddVerticalMenu_Click(object sender, RoutedEventArgs e)
        {
            AddElement("MenuVertical", "МенюВертикальное", "Главная;Проекты;Настройки;Справка", 190, 190);
        }

        private void AddHorizontalMenu_Click(object sender, RoutedEventArgs e)
        {
            AddElement("MenuHorizontal", "МенюГоризонтальное", "Главная;Проекты;Настройки;Справка", 520, 48);
        }

        private void AddDropDownMenu_Click(object sender, RoutedEventArgs e)
        {
            AddElement("MenuDropDown", "ВыпадающееМеню", "Выберите раздел;Главная;Проекты;Настройки;Справка", 230, 42);
        }

        private void AddSidebarTemplate_Click(object sender, RoutedEventArgs e)
        {
            AddElement("MenuVertical", "БоковоеМеню", "Главная;Рабочая область;Компоненты;Настройки;Справка", 205, 250);
            SetStatus("Добавлен шаблон бокового меню. Измените пункты через поле «Текст» в свойствах.");
        }

        private void AddTopbarTemplate_Click(object sender, RoutedEventArgs e)
        {
            AddElement("MenuHorizontal", "ВерхнееМеню", "Файл;Проект;Вид;Инструменты;Справка", 560, 52);
            SetStatus("Добавлен шаблон верхнего меню. Измените пункты через поле «Текст» в свойствах.");
        }

        private void ApplyCanvasSize_Click(object sender, RoutedEventArgs e)
        {
            double width, height;
            if (!double.TryParse(CanvasWidthBox.Text, out width) ||
                !double.TryParse(CanvasHeightBox.Text, out height) ||
                width < 320 || width > 4000 || height < 240 || height > 3000)
            {
                MessageBox.Show(this, "Размер рабочей области: ширина 320–4000, высота 240–3000.",
                    "Некорректный размер", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _project.CanvasWidth = width;
            _project.CanvasHeight = height;
            SyncCanvasSize();
            _commands.MarkDirtyOnLoad();
            UpdateProjectTitle();
            SetStatus("Размер рабочей области сохранён в проекте: " + width + " × " + height + ".");
        }

        private void SyncCanvasSize()
        {
            if (_project == null) return;
            if (_project.CanvasWidth < 320 || _project.CanvasWidth > 4000) _project.CanvasWidth = 800;
            if (_project.CanvasHeight < 240 || _project.CanvasHeight > 3000) _project.CanvasHeight = 500;
            var width = _project.CanvasWidth;
            var height = _project.CanvasHeight;
            DesignCanvas.Width = width;
            DesignCanvas.Height = height;
            DesignSurface.Width = width;
            DesignSurface.Height = height;
            CanvasWidthBox.Text = width.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            CanvasHeightBox.Text = height.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }

        private void CheckUpdates_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "https://github.com/sergeysikorskiycca-hash/Solar_PV/releases",
                    UseShellExecute = true
                });
                SetStatus("Открыта страница выпусков. Встроенный механизм установки обновлений ещё предстоит подключить.");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Не удалось открыть страницу обновлений",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}