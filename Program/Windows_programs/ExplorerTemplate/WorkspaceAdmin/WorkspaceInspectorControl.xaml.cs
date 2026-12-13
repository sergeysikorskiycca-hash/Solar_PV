using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExplorerTemplate.WorkspaceAdmin;

public partial class WorkspaceInspectorControl : UserControl
{
    private MainWindow? _owner;
    private WorkspaceAdminSettings _settings = new();
    private List<InspectorEntry> _entries = new();
    private bool _loading;
    private IReadOnlyDictionary<string, string> _colors = new Dictionary<string, string>();
    private WorkspacePaletteEntry? _originalForegroundEntry;
    private WorkspacePaletteEntry? _originalBackgroundEntry;

    public WorkspaceInspectorControl() => InitializeComponent();

    internal void Initialize(MainWindow owner, WorkspaceAdminSettings settings)
    {
        _owner = owner;
        _settings = settings;
        RefreshEntries();
    }

    internal void Refresh(WorkspaceAdminSettings settings)
    {
        _settings = settings;
        RefreshEntries();
    }

    private void RefreshEntries(string? selectedId = null)
    {
        if (_owner is null) return;
        string[] selectedIds = selectedId is null
            ? SceneObjectsList.SelectedItems.Cast<InspectorEntry>().Select(x => x.Id).ToArray()
            : new[] { selectedId! };
        _loading = true;
        _entries = new List<InspectorEntry>();
        foreach (var descriptor in WorkspaceObjectRegistry.All)
            _entries.Add(new InspectorEntry(descriptor.Id, descriptor.DisplayName, descriptor.Description,
                descriptor.PalettePrefix, true, false, null, null));
        foreach (var group in _settings.Groups)
            _entries.Add(new InspectorEntry("custom-group:" + group.Key, group.Value.Name,
                $"Группа: {group.Value.MemberIds.Count} элементов.", string.Empty, false, true, null, null));
        foreach (var element in WorkspaceSceneController.GetEditableElements(_owner.WorkspaceRoot))
        {
            var parent = WorkspaceObjectRegistry.Find(element.GroupId)!;
            _entries.Add(new InspectorEntry(element.Id, element.DisplayName, element.Description,
                parent.PalettePrefix, false, false, element, null));
        }
        foreach (var text in WorkspaceSceneController.GetEditableTextElements(_owner.WorkspaceRoot))
        {
            var parent = WorkspaceObjectRegistry.Find(text.GroupId)!;
            _entries.Add(new InspectorEntry(text.Id, text.DisplayName, "Текстовый элемент рабочей зоны.",
                parent.PalettePrefix, false, false, null, text));
        }
        SceneObjectsList.ItemsSource = _entries;
        SceneObjectsList.SelectedItems.Clear();
        foreach (string id in selectedIds)
        {
            var entry = _entries.FirstOrDefault(x => x.Id == id);
            if (entry is not null) SceneObjectsList.SelectedItems.Add(entry);
        }
        _loading = false;
        LoadSelectedProperties();
    }

    public void SelectSceneItem(string id, bool additive)
    {
        string? groupId = FindCustomGroupForMember(id);
        string targetId = groupId is null ? id : "custom-group:" + groupId;
        var entry = _entries.FirstOrDefault(x => x.Id == targetId);
        if (entry is null) { RefreshEntries(); entry = _entries.FirstOrDefault(x => x.Id == targetId); }
        if (entry is null) return;
        _loading = true;
        if (!additive) SceneObjectsList.SelectedItems.Clear();
        if (additive && SceneObjectsList.SelectedItems.Contains(entry))
            SceneObjectsList.SelectedItems.Remove(entry);
        else if (!SceneObjectsList.SelectedItems.Contains(entry))
            SceneObjectsList.SelectedItems.Add(entry);
        _loading = false;
        LoadSelectedProperties();
    }

    public void SelectSceneItems(IEnumerable<string> ids, bool additive)
    {
        _loading = true;
        if (!additive) SceneObjectsList.SelectedItems.Clear();
        foreach (string id in ids.Distinct(StringComparer.Ordinal))
        {
            string? groupId = FindCustomGroupForMember(id);
            string targetId = groupId is null ? id : "custom-group:" + groupId;
            var entry = _entries.FirstOrDefault(x => x.Id == targetId);
            if (entry is not null && !SceneObjectsList.SelectedItems.Contains(entry))
                SceneObjectsList.SelectedItems.Add(entry);
        }
        _loading = false;
        LoadSelectedProperties();
    }

    public IReadOnlyList<string> GetDragMemberIds(string clickedId)
    {
        string? groupId = FindCustomGroupForMember(clickedId);
        return groupId is not null && _settings.Groups.TryGetValue(groupId, out var group)
            ? group.MemberIds.ToArray() : new[] { clickedId };
    }

    public bool IsLocked(string id)
    {
        if (id.StartsWith("custom-group:", StringComparison.Ordinal))
        {
            string groupId = id["custom-group:".Length..];
            return !_settings.Groups.TryGetValue(groupId, out var group) ||
                   group.IsLocked || group.MemberIds.Any(memberId => IsLockedCore(memberId));
        }

        string? customGroupId = FindCustomGroupForMember(id);
        if (customGroupId is not null &&
            _settings.Groups.TryGetValue(customGroupId, out var customGroup) && customGroup.IsLocked)
            return true;

        return IsLockedCore(id);
    }

    public bool IsSelectionLocked(IEnumerable<string> memberIds) =>
        _owner is null || memberIds.Any(IsLocked);

    public bool IsSceneItemSelected(string id)
    {
        string? groupId = FindCustomGroupForMember(id);
        string targetId = groupId is null ? id : "custom-group:" + groupId;
        return SceneObjectsList.SelectedItems.Cast<InspectorEntry>().Any(x => x.Id == targetId);
    }

    public IReadOnlyList<string> GetSelectedDragMemberIds()
    {
        return SceneObjectsList.SelectedItems.Cast<InspectorEntry>()
            .SelectMany(entry =>
            {
                if (entry.IsCustomGroup &&
                    _settings.Groups.TryGetValue(entry.Id["custom-group:".Length..], out var group))
                    return (IEnumerable<string>)group.MemberIds;
                if (entry.SceneElement is not null || entry.TextElement is not null)
                    return new[] { entry.Id };
                return Array.Empty<string>();
            })
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private bool IsLockedCore(string id)
    {
        if (id.StartsWith("workspace-text:", StringComparison.Ordinal))
        {
            if (_settings.Texts.TryGetValue(id, out var textSettings) && textSettings.IsLocked == true)
                return true;
            if (_owner is null) return true;
            var textElement = WorkspaceSceneController.GetEditableTextElements(_owner.WorkspaceRoot)
                .FirstOrDefault(x => x.Id == id);
            return textElement is null || IsLockedCore(textElement.GroupId);
        }

        if (id.StartsWith("element:", StringComparison.Ordinal))
        {
            if (_settings.Elements.TryGetValue(id, out var elementSettings) && elementSettings.IsLocked == true)
                return true;
            if (_owner is null) return true;
            var sceneElement = WorkspaceSceneController.GetEditableElements(_owner.WorkspaceRoot)
                .FirstOrDefault(x => x.Id == id);
            return sceneElement is null || IsLockedCore(sceneElement.GroupId);
        }

        if (WorkspaceObjectRegistry.Find(id) is not null)
            return !_settings.Objects.TryGetValue(id, out var obj) || obj.IsLocked;

        return true;
    }

    internal bool IsInheritedLocked(string id)
    {
        string? customGroupId = FindCustomGroupForMember(id);
        if (customGroupId is not null &&
            _settings.Groups.TryGetValue(customGroupId, out var customGroup) && customGroup.IsLocked)
            return true;
        if (_owner is null) return true;
        var text = WorkspaceSceneController.GetEditableTextElements(_owner.WorkspaceRoot)
            .FirstOrDefault(x => x.Id == id);
        if (text is not null) return IsLockedCore(text.GroupId);
        var shape = WorkspaceSceneController.GetEditableElements(_owner.WorkspaceRoot)
            .FirstOrDefault(x => x.Id == id);
        return shape is not null && IsLockedCore(shape.GroupId);
    }

    private bool? GetLocalLockState(InspectorEntry entry)
    {
        if (entry.IsCustomGroup &&
            _settings.Groups.TryGetValue(entry.Id["custom-group:".Length..], out var custom))
            return custom.IsLocked;
        if (entry.IsGroup)
            return _settings.Objects.TryGetValue(entry.Id, out var obj) ? obj.IsLocked : true;
        if (entry.SceneElement is not null)
            return _settings.Elements.TryGetValue(entry.Id, out var element) ? element.IsLocked : null;
        if (entry.TextElement is not null)
            return _settings.Texts.TryGetValue(entry.Id, out var text) ? text.IsLocked : null;
        return null;
    }

    private string? FindCustomGroupForMember(string id) =>
        _settings.Groups.FirstOrDefault(x => x.Value.MemberIds.Contains(id, StringComparer.Ordinal)).Key;

    private InspectorEntry? Current => SceneObjectsList.SelectedItem as InspectorEntry;

    private void SceneObjectsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) LoadSelectedProperties();
    }

    private void LoadSelectedProperties()
    {
        InspectorEntry[] selected = SceneObjectsList.SelectedItems.Cast<InspectorEntry>().ToArray();
        _loading = true;
        if (selected.Length == 0)
        {
            ObjectTitle.Text = string.Empty;
            ObjectDescription.Text = "Выберите объект или часть сцены.";
            WidthBox.Text = HeightBox.Text = PositionXBox.Text = PositionYBox.Text = string.Empty;
            TextValueBox.Text = FontSizeBox.Text = FontFamilyBox.Text = string.Empty;
            LockedBox.IsChecked = null;
            LockedBox.IsEnabled = false;
            LockedBox.Content = "Закрепить (запретить перемещение)";
            VisibleBox.IsChecked = null;
            PaletteList.ItemsSource = null;
            ForegroundPaletteBox.ItemsSource = null;
            BackgroundPaletteBox.ItemsSource = null;
            PaletteParameterText.Text = string.Empty;
            SetPropertyControlsEnabled(false);
            _loading = false;
            return;
        }

        if (selected.Length > 1)
        {
            ObjectTitle.Text = $"Выбрано элементов: {selected.Length}";
            ObjectDescription.Text = "Множественное выделение. Для изменения общих свойств выберите один элемент; объединение доступно для выбранных частей.";
            WidthBox.Text = HeightBox.Text = PositionXBox.Text = PositionYBox.Text = string.Empty;
            TextValueBox.Text = FontSizeBox.Text = FontFamilyBox.Text = string.Empty;
            bool[] locks = selected.Select(x => IsLocked(x.Id)).Distinct().ToArray();
            LockedBox.IsChecked = locks.Length == 1 ? locks[0] : null;
            LockedBox.IsEnabled = false;
            LockedBox.Content = "Состояние закрепления выделения";
            VisibleBox.IsChecked = null;
            PaletteList.ItemsSource = null;
            ForegroundPaletteBox.ItemsSource = null;
            BackgroundPaletteBox.ItemsSource = null;
            PaletteParameterText.Text = string.Empty;
            SetPropertyControlsEnabled(false);
            _loading = false;
            return;
        }

        InspectorEntry entry = selected[0];
        ObjectTitle.Text = entry.DisplayName;
        ObjectDescription.Text = entry.Description;
        bool individual = entry.SceneElement is not null || entry.TextElement is not null;
        SetPropertyControlsEnabled(true);
        WidthBox.IsEnabled = HeightBox.IsEnabled = PositionXBox.IsEnabled = PositionYBox.IsEnabled =
            entry.IsGroup || individual;
        VisibleBox.IsEnabled = !entry.IsCustomGroup;
        TextValueBox.IsEnabled = FontSizeBox.IsEnabled = FontFamilyBox.IsEnabled = entry.TextElement is not null;
        TextValueBox.Text = entry.TextElement?.Element.Text ?? string.Empty;
        FontSizeBox.Text = entry.TextElement?.Element.FontSize.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        FontFamilyBox.Text = entry.TextElement?.Element.FontFamily.Source ?? string.Empty;
        double width = 0, height = 0, offsetX = 0, offsetY = 0;
        bool inheritedLock = entry.IsCustomGroup
            ? _settings.Groups.TryGetValue(entry.Id["custom-group:".Length..], out var selectedGroup) &&
              !selectedGroup.IsLocked && selectedGroup.MemberIds.Any(IsLockedCore)
            : !entry.IsGroup && IsInheritedLocked(entry.Id);
        bool? localLock = GetLocalLockState(entry);
        LockedBox.IsChecked = inheritedLock || localLock == true;
        LockedBox.IsEnabled = !inheritedLock;
        LockedBox.Content = inheritedLock ? "Закреплено родительской группой" : "Закрепить (запретить перемещение)";
        LockedBox.ToolTip = inheritedLock
            ? "Сначала снимите закрепление с родительского объекта или пользовательской группы. Локальное состояние этого элемента сохраняется."
            : "Локальное закрепление элемента. Закрепление родителя действует независимо.";

        if (entry.IsGroup && _owner is not null)
        {
            var size = WorkspaceSceneController.GetObjectBaseSize(_owner.WorkspaceRoot, entry.Id);
            width = size.Width; height = size.Height;
            _settings.Objects.TryGetValue(entry.Id, out var layout);
            VisibleBox.IsChecked = layout?.IsVisible ?? true;
            offsetX = layout?.OffsetX ?? 0; offsetY = layout?.OffsetY ?? 0;
        }
        else if (entry.SceneElement is not null)
        {
            var size = WorkspaceSceneController.GetElementBaseSize(entry.SceneElement.Element);
            _settings.Elements.TryGetValue(entry.Id, out var layout);
            width = size.Width * (layout?.ScaleX ?? 1); height = size.Height * (layout?.ScaleY ?? 1);
            VisibleBox.IsChecked = layout?.IsVisible ?? true;
            offsetX = layout?.OffsetX ?? 0; offsetY = layout?.OffsetY ?? 0;
        }
        else if (entry.TextElement is not null)
        {
            var size = WorkspaceSceneController.GetTextBaseSize(entry.TextElement.Element);
            _settings.Texts.TryGetValue(entry.Id, out var layout);
            width = layout?.Width ?? size.Width; height = layout?.Height ?? size.Height;
            VisibleBox.IsChecked = layout?.IsVisible ?? true;
            offsetX = layout?.OffsetX ?? 0; offsetY = layout?.OffsetY ?? 0;
        }
        else if (entry.IsCustomGroup)
        {
            VisibleBox.IsChecked = true;
        }

        WidthBox.Text = width > 0 ? width.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
        HeightBox.Text = height > 0 ? height.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
        PositionXBox.Text = offsetX.ToString("0.##", CultureInfo.InvariantCulture);
        PositionYBox.Text = offsetY.ToString("0.##", CultureInfo.InvariantCulture);
        _colors = ThemeManager.ReadWorkspaceColors();
        PaletteList.ItemsSource = string.IsNullOrEmpty(entry.PalettePrefix) ? Array.Empty<WorkspacePaletteEntry>() :
            _colors.Where(x => x.Key.StartsWith(entry.PalettePrefix, StringComparison.Ordinal))
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => new WorkspacePaletteEntry(x.Key,
                    WorkspaceAdminWindow.GetPaletteDisplayName(x.Key, entry.PalettePrefix),
                    x.Value, new SolidColorBrush(WorkspaceAdminWindow.ParseColor(x.Value)))).ToArray();
        if (entry.TextElement is not null)
        {
            _settings.Texts.TryGetValue(entry.Id, out WorkspaceTextSettings? textSettings);
            PopulateTextPaletteSelectors(entry.TextElement.Element, textSettings);
        }
        else
        {
            ForegroundPaletteBox.ItemsSource = null;
            BackgroundPaletteBox.ItemsSource = null;
        }
        PaletteParameterText.Text = string.Empty;
        _loading = false;
    }

    private void SetPropertyControlsEnabled(bool enabled)
    {
        WidthBox.IsEnabled = HeightBox.IsEnabled = PositionXBox.IsEnabled = PositionYBox.IsEnabled = enabled;
        LockedBox.IsEnabled = VisibleBox.IsEnabled = enabled;
        TextValueBox.IsEnabled = FontSizeBox.IsEnabled = FontFamilyBox.IsEnabled = enabled;
        ForegroundPaletteBox.IsEnabled = BackgroundPaletteBox.IsEnabled = PaletteList.IsEnabled = enabled;
    }

    private void SaveProperties_Click(object sender, RoutedEventArgs e)
    {
        if (_owner is null || SceneObjectsList.SelectedItems.Count != 1 ||
            Current is not InspectorEntry entry) return;
        bool visible = VisibleBox.IsChecked == true;
        bool? localLocked = LockedBox.IsEnabled ? LockedBox.IsChecked == true : GetLocalLockState(entry);
        double offsetX = ReadOffset(PositionXBox.Text), offsetY = ReadOffset(PositionYBox.Text);

        if (entry.IsCustomGroup)
        {
            string id = entry.Id["custom-group:".Length..];
            if (_settings.Groups.TryGetValue(id, out var group)) group.IsLocked = localLocked == true;
        }
        else if (entry.IsGroup)
        {
            if (!TrySize(out double w, out double h)) return;
            var size = WorkspaceSceneController.GetObjectBaseSize(_owner.WorkspaceRoot, entry.Id);
            _settings.Objects.TryGetValue(entry.Id, out var old);
            _settings.Objects[entry.Id] = new WorkspaceObjectLayout {
                OffsetX = offsetX, OffsetY = offsetY, ScaleX = w / size.Width, ScaleY = h / size.Height,
                IsLocked = localLocked == true, IsVisible = visible };
        }
        else if (entry.TextElement is not null)
        {
            if (!TrySize(out double w, out double h)) return;
            _settings.Texts.TryGetValue(entry.Id, out WorkspaceTextSettings? old);
            double? font = double.TryParse(FontSizeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double fs) && fs > 0 ? fs : old?.FontSize;
            _settings.Texts[entry.Id] = new WorkspaceTextSettings {
                Text = TextValueBox.Text, FontSize = font,
                FontFamily = string.IsNullOrWhiteSpace(FontFamilyBox.Text) ? old?.FontFamily : FontFamilyBox.Text,
                ForegroundPaletteKey = (ForegroundPaletteBox.SelectedItem as WorkspacePaletteEntry)?.Key ?? old?.ForegroundPaletteKey,
                BackgroundPaletteKey = (BackgroundPaletteBox.SelectedItem as WorkspacePaletteEntry)?.Key ?? old?.BackgroundPaletteKey,
                OffsetX = offsetX, OffsetY = offsetY, Width = w, Height = h,
                IsLocked = localLocked, IsVisible = visible };
        }
        else if (entry.SceneElement is not null)
        {
            if (!TrySize(out double w, out double h)) return;
            var size = WorkspaceSceneController.GetElementBaseSize(entry.SceneElement.Element);
            _settings.Elements.TryGetValue(entry.Id, out WorkspaceElementLayout? old);
            _settings.Elements[entry.Id] = new WorkspaceElementLayout {
                OffsetX = offsetX, OffsetY = offsetY, ScaleX = w / size.Width, ScaleY = h / size.Height,
                IsVisible = visible, IsLocked = localLocked };
        }

        WorkspaceAdminStore.Save(_settings);
        _owner.ApplyWorkspaceAdminSettings(_settings);
        Refresh(_settings);
        StatusText.Text = "Свойства применены и сохранены.";
    }

    private static double ReadOffset(string value) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double result) ? result : 0;

    private bool TrySize(out double width, out double height)
    {
        width = 0;
        height = 0;
        bool ok = double.TryParse(WidthBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out width) &&
                  double.TryParse(HeightBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out height) &&
                  width > 0 && height > 0;
        if (!ok) StatusText.Text = "Введите корректные положительные ширину и высоту.";
        return ok;
    }

    private void GroupSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = SceneObjectsList.SelectedItems.Cast<InspectorEntry>().ToArray();
        var ids = selected
            .SelectMany(x => x.IsCustomGroup && _settings.Groups.TryGetValue(x.Id["custom-group:".Length..], out var group)
                ? (IEnumerable<string>)group.MemberIds
                : x.SceneElement is not null || x.TextElement is not null ? new[] { x.Id } : Array.Empty<string>())
            .Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count < 2) { StatusText.Text = "Выделите не менее двух отдельных частей, используя Ctrl+щелчок."; return; }
        foreach (var oldGroup in selected.Where(x => x.IsCustomGroup))
            _settings.Groups.Remove(oldGroup.Id["custom-group:".Length..]);
        string id = Guid.NewGuid().ToString("N");
        _settings.Groups[id] = new WorkspaceCustomGroup {
            Name = "Группа " + (_settings.Groups.Count + 1).ToString(CultureInfo.InvariantCulture),
            MemberIds = ids, IsLocked = true };
        WorkspaceAdminStore.Save(_settings);
        RefreshEntries("custom-group:" + id);
        StatusText.Text = $"Создана группа из {ids.Count} элементов.";
    }

    private void UngroupSelected_Click(object sender, RoutedEventArgs e)
    {
        var ids = SceneObjectsList.SelectedItems.Cast<InspectorEntry>()
            .Where(x => x.IsCustomGroup).Select(x => x.Id["custom-group:".Length..]).ToArray();
        if (ids.Length == 0) { StatusText.Text = "Выберите созданную группу для разъединения."; return; }
        foreach (string id in ids) _settings.Groups.Remove(id);
        WorkspaceAdminStore.Save(_settings);
        RefreshEntries();
        StatusText.Text = "Группа разъединена. Все элементы сохранены.";
    }

    private void PopulateTextPaletteSelectors(TextBlock target, WorkspaceTextSettings? saved)
    {
        WorkspacePaletteEntry[] entries = _colors.OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => new WorkspacePaletteEntry(x.Key,
                WorkspaceAdminWindow.GetPaletteDisplayName(x.Key, string.Empty),
                x.Value, new SolidColorBrush(WorkspaceAdminWindow.ParseColor(x.Value))))
            .ToArray();
        _originalForegroundEntry = new WorkspacePaletteEntry(string.Empty,
            "Исходный цвет текста (без переопределения)", string.Empty, target.Foreground);
        _originalBackgroundEntry = new WorkspacePaletteEntry(string.Empty,
            "Исходный фон (без переопределения)", string.Empty, target.Background);
        ForegroundPaletteBox.ItemsSource = new[] { _originalForegroundEntry }.Concat(entries).ToArray();
        BackgroundPaletteBox.ItemsSource = new[] { _originalBackgroundEntry }.Concat(entries).ToArray();
        ForegroundPaletteBox.SelectedItem = entries.FirstOrDefault(x => x.Key == saved?.ForegroundPaletteKey) ?? _originalForegroundEntry;
        BackgroundPaletteBox.SelectedItem = entries.FirstOrDefault(x => x.Key == saved?.BackgroundPaletteKey) ?? _originalBackgroundEntry;
    }

    private void ChooseForegroundColor_Click(object sender, RoutedEventArgs e) =>
        ChooseTextPaletteColor(ForegroundPaletteBox);

    private void ChooseBackgroundColor_Click(object sender, RoutedEventArgs e) =>
        ChooseTextPaletteColor(BackgroundPaletteBox);

    private void ChooseTextPaletteColor(ComboBox selector)
    {
        if (_owner is null || selector.SelectedItem is not WorkspacePaletteEntry entry ||
            string.IsNullOrWhiteSpace(entry.Key))
        {
            StatusText.Text = "Сначала выберите образец из палитры.";
            return;
        }
        if (!NativeColorDialog.TryChoose(WorkspaceAdminWindow.ParseColor(entry.Value),
            new WindowInteropHelper(Window.GetWindow(this)).Handle, out string value))
            return;
        WorkspaceAdminStore.ExecuteChange(() => ThemeManager.UpdateWorkspaceColor(entry.Key, value));
        var updated = WorkspaceAdminStore.Load();
        _owner.ApplyWorkspaceAdminSettings(updated);
        Refresh(updated);
        StatusText.Text = $"Образец «{entry.DisplayName}» обновлён в общей палитре.";
    }

    private void PaletteList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PaletteList.SelectedItem is WorkspacePaletteEntry entry) PaletteParameterText.Text = entry.DisplayName;
    }

    private void ChooseColor_Click(object sender, RoutedEventArgs e)
    {
        if (_owner is null || PaletteList.SelectedItem is not WorkspacePaletteEntry entry) return;
        if (!NativeColorDialog.TryChoose(WorkspaceAdminWindow.ParseColor(entry.Value),
            new WindowInteropHelper(Window.GetWindow(this)).Handle, out string value)) return;
        WorkspaceAdminStore.ExecuteChange(() => ThemeManager.UpdateWorkspaceColor(entry.Key, value));
        var updated = WorkspaceAdminStore.Load();
        _owner.ApplyWorkspaceAdminSettings(updated);
        Refresh(updated);
        StatusText.Text = "Цвет изменён и сохранён в общей палитре рабочей зоны.";
    }

    private sealed record InspectorEntry(string Id, string DisplayName, string Description,
        string PalettePrefix, bool IsGroup, bool IsCustomGroup,
        WorkspaceSceneElement? SceneElement, WorkspaceTextSceneElement? TextElement);
}
