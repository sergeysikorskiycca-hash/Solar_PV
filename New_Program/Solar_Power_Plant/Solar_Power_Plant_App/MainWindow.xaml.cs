using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using Svg.Skia;
using System.IO;
using System.Diagnostics;
using System.Text.Json;
using SolarPowerPlant.Connections.Devices.ESP8266;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SolarPowerPlant.Connections;
using SolarPowerPlant.Connections.Core;

namespace SolarPowerPlant;

public partial class MainWindow : Window
{
    private const float SceneWidth = 1409f;
    private const float SceneHeight = 905f;
    private readonly List<SceneObjectState> _sceneObjects = [];
    private readonly Dictionary<string, string> _objectNames = new(StringComparer.Ordinal);
    private ObjectTrashService? _objectTrash;
    private UserObjectService? _userObjects;
    private SceneObjectState? _dragObject;
    private Point _dragStart;
    private float _dragStartX;
    private float _dragStartY;
    private float _dragStartWidth;
    private float _dragStartHeight;
    private bool _resizingObject;
    private string _projectRoot = string.Empty;
    private string _namesFilePath = string.Empty;
    private SKColor _canvasBackground;
    private SKColor _selectionShadow;
    private SKColor _resizeHandleColor;
    private SceneObjectState? _selectedObject;
    private ConnectionWindow? _connectionWindow;
    private ConnectionDiagnosticsView? _diagnosticsView;
    private readonly DispatcherTimer _deviceClockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _linkControlPending;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        ConnectionStatus.Changed += ConnectionStatus_Changed;
        _deviceClockTimer.Tick += (_, _) =>
        {
            UpdateConnectionIndicator();
            RefreshLiveMeasurementObjects();
        };
        _deviceClockTimer.Start();
        Closing += (_, _) =>
        {
            _diagnosticsView?.Dispose();
            _connectionWindow?.Shutdown();
        };
        Closed += (_, _) =>
        {
            ConnectionStatus.Changed -= ConnectionStatus_Changed;
            _deviceClockTimer.Stop();
            DisposeScene();
        };
        UpdateConnectionIndicator();
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _projectRoot = FindProjectRoot();
            LoadSavedConnectionSelection();
            var appBase = AppContext.BaseDirectory;
            _userObjects = new UserObjectService(_projectRoot, UpdaterService.DataDirectory);
            _objectTrash = new ObjectTrashService(_projectRoot, UpdaterService.DataDirectory);
            _objectTrash.ResetToOriginalScene();
            _namesFilePath = Path.Combine(UpdaterService.DataDirectory, "object-names.json");
            LoadObjectNames();
            RemoveUserObjectNames();

            var layers = SceneComposer.BuildLayers(_projectRoot, appBase, MeasurementSourceCatalog.ResolveDisplayValue);
            LoadSelectionShadowColor(Path.Combine(appBase, "themes", "workspace", "colors.json"));
            LoadSceneLayers(layers);
            BuildObjectTree();

            SceneCanvas.InvalidateVisual();
            StatusText.Text = $"Готово  |  Объектов сцены: {_sceneObjects.Count}  |  Щёлкните по объекту, чтобы выделить его";
            UpdaterService.ConfirmSuccessfulStartup();
        }
        catch (Exception exception)
        {
            StatusText.Text = "Ошибка загрузки энергетической схемы";
            SystemDialog.Show(this, 
                exception.Message + Environment.NewLine + Environment.NewLine +
                "Сцена не загружена. Программа будет закрыта, чтобы не оставлять пустое рабочее окно.",
                "Solar Power Plant",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Close();
        }
    }

    private void LoadSavedConnectionSelection()
    {
        try
        {
            var settingsPath = Path.Combine(
                UpdaterService.DataDirectory, "Connections", "connection-settings.json");
            if (File.Exists(settingsPath))
            {
                var settings = JsonSerializer.Deserialize<ConnectionSettings>(File.ReadAllText(settingsPath));
                ConnectionStatus.SetSelectedPort(settings?.SelectedPortName);
            }
        }
        catch
        {
            ConnectionStatus.SetDisconnected();
        }
    }

    private void ConnectionStatus_Changed(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(UpdateConnectionIndicator));
            return;
        }

        UpdateConnectionIndicator();
    }

    private void UpdateConnectionIndicator()
    {
        if (!IsInitialized)
            return;

        ConnectionStatusLamp.Fill = GetConnectionIndicatorBrush(ConnectionStatus.State);

        ConnectionPortText.Text = ConnectionStatus.State switch
        {
            ConnectionIndicatorState.Connected => $"{ConnectionStatus.TransportName} {ConnectionStatus.Endpoint}",
            ConnectionIndicatorState.Failed => $"Ошибка: {ConnectionStatus.Endpoint ?? "соединение"}",
            _ => ConnectionStatus.SelectedPortName is null ? "Нет соединения" : $"USB {ConnectionStatus.SelectedPortName}"
        };

        if (ConnectionStatus.DeviceTimeUtc is DateTimeOffset rtcTime
            && ConnectionStatus.DeviceTimeReceivedTimestamp is long receivedAt
            && Stopwatch.GetElapsedTime(receivedAt).TotalSeconds <= 10)
        {
            var currentRtcTime = rtcTime + Stopwatch.GetElapsedTime(receivedAt);
            DeviceClockText.Text = currentRtcTime.ToLocalTime().ToString("HH:mm:ss")
                + (ConnectionStatus.DeviceTimeQualityValid ? string.Empty : "*");
        }
        else
        {
            DeviceClockText.Text = "--:--:--";
        }

        ConnectionStatusLamp.ToolTip = ConnectionStatus.State switch
        {
            ConnectionIndicatorState.Connected when ConnectionStatus.DeviceIdentified
                => $"Транспорт подключён. Контроллер: {ConnectionStatus.DeviceModel}; прошивка {ConnectionStatus.FirmwareVersion}.",
            ConnectionIndicatorState.Connected
                => "Транспорт открыт, но идентификация совместимого контроллера ещё не подтверждена.",
            ConnectionIndicatorState.Failed => "Ошибка транспортного соединения.",
            _ => "Контроллер не подключён."
        };
        DeviceClockText.ToolTip = DeviceClockText.Text == "--:--:--"
            ? "Время DS3231 ещё не получено или данные устарели."
            : ConnectionStatus.DeviceTimeQualityValid
                ? "Текущее время RTC DS3231, преобразованное в местное время компьютера."
                : "Показание DS3231 отображается для контроля, но качество не подтверждено: OSF установлен или статус RTC не удалось проверить.";

        GatewayStatusLamp.Fill = GetDeviceLinkBrush(ConnectionStatus.GatewayLinkState);
        Sensor1StatusLamp.Fill = GetDeviceLinkBrush(ConnectionStatus.GetSensorLinkState(1));
        Sensor2StatusLamp.Fill = GetDeviceLinkBrush(ConnectionStatus.GetSensorLinkState(2));
        GatewayStatusButton.IsEnabled = ConnectionStatus.DeviceIdentified
            && ConnectionStatus.GatewayCommunicationEnabled.HasValue
            && !_linkControlPending;
        var sensorControlsEnabled = ConnectionStatus.DeviceIdentified
            && ConnectionStatus.GatewayCommunicationEnabled == true
            && ConnectionStatus.GatewayLinkState == DeviceLinkState.Connected
            && !_linkControlPending;
        Sensor1StatusButton.IsEnabled = sensorControlsEnabled;
        Sensor2StatusButton.IsEnabled = sensorControlsEnabled;

        GatewayStatusButton.ToolTip = GetGatewayToolTip(ConnectionStatus.GatewayLinkState);
        Sensor1StatusButton.ToolTip = GetSensorToolTip(1, ConnectionStatus.GetSensorLinkState(1));
        Sensor2StatusButton.ToolTip = GetSensorToolTip(2, ConnectionStatus.GetSensorLinkState(2));
    }

    private static System.Windows.Media.Brush GetConnectionIndicatorBrush(ConnectionIndicatorState state)
    {
        var resourceKey = state switch
        {
            ConnectionIndicatorState.Connected => "SystemStatusBackground",
            ConnectionIndicatorState.Failed => "SystemWindowBackground",
            _ => "SystemSurfaceBorder"
        };
        return (System.Windows.Media.Brush)Application.Current.FindResource(resourceKey);
    }

    private static System.Windows.Media.Brush GetDeviceLinkBrush(DeviceLinkState state)
    {
        var resourceKey = state switch
        {
            DeviceLinkState.Connected => "SystemStatusBackground",
            DeviceLinkState.Waiting => "SystemSelectionBackground",
            DeviceLinkState.Disconnected or DeviceLinkState.Failed => "SystemWindowBackground",
            _ => "SystemSurfaceBorder"
        };
        return (System.Windows.Media.Brush)Application.Current.FindResource(resourceKey);
    }

    private static string GetGatewayToolTip(DeviceLinkState state) => state switch
    {
        DeviceLinkState.Connected => "Связь со шлюзом подтверждена обменом кадрами по UART. Нажмите, чтобы приостановить обмен.",
        DeviceLinkState.Waiting => "Коммутатор ожидает ответа Gateway. Нажмите, чтобы повторно разрешить обмен и запросить свежий ответ.",
        DeviceLinkState.Disabled => "Обмен Switchboard ↔ Gateway приостановлен. Нажмите, чтобы восстановить обмен.",
        DeviceLinkState.Disconnected => "Gateway не отвечает по UART. Нажмите, чтобы повторно разрешить обмен и проверить связь.",
        _ => "Состояние Gateway ещё не подтверждено."
    };

    private static string GetSensorToolTip(int sensorId, DeviceLinkState state) => state switch
    {
        DeviceLinkState.Connected => $"Связь с датчиком {sensorId} подтверждена свежими пакетами ESP-NOW. Нажмите, чтобы приостановить телеметрию этого датчика.",
        DeviceLinkState.Disabled => $"Передача измерений датчика {sensorId} приостановлена. Короткие статусные ESP-NOW кадры продолжают подтверждать доступность и позволяют восстановить передачу. Нажмите, чтобы включить измерения.",
        DeviceLinkState.Disconnected => $"Датчик {sensorId} не передаёт свежие пакеты. Нажмите, чтобы запросить включение телеметрии.",
        DeviceLinkState.Waiting => $"Ожидается подтверждение датчика {sensorId}.",
        _ => $"Состояние датчика {sensorId} пока неизвестно: сначала должна быть подтверждена связь со шлюзом."
    };

    private async void GatewayStatusButton_Click(object sender, RoutedEventArgs e)
    {
        if (!ConnectionStatus.DeviceIdentified)
            return;

        if (ConnectionStatus.GatewayCommunicationEnabled is not bool currentlyEnabled)
            return;

        var enable = !currentlyEnabled || ConnectionStatus.GatewayLinkState != DeviceLinkState.Connected;
        var connection = EnsureConnectionWindow();
        _linkControlPending = true;
        UpdateConnectionIndicator();
        try
        {
            await connection.SetGatewayLinkEnabledAsync(enable);
            StatusText.Text = enable
                ? "Обмен со шлюзом разрешён. Ожидается первый подтверждённый ответ Gateway."
                : "Обмен со шлюзом приостановлен.";
        }
        catch (Exception exception)
        {
            StatusText.Text = "Не удалось переключить связь со шлюзом: " + exception.Message;
            connection.ReportDiagnostic("Ошибка управления связью Gateway: " + exception.Message);
        }
        finally
        {
            _linkControlPending = false;
            UpdateConnectionIndicator();
        }
    }

    private async void Sensor1StatusButton_Click(object sender, RoutedEventArgs e)
        => await ToggleSensorLinkAsync(1);

    private async void Sensor2StatusButton_Click(object sender, RoutedEventArgs e)
        => await ToggleSensorLinkAsync(2);

    private async Task ToggleSensorLinkAsync(int sensorId)
    {
        if (!ConnectionStatus.DeviceIdentified
            || ConnectionStatus.GatewayLinkState != DeviceLinkState.Connected)
            return;

        var currentState = ConnectionStatus.GetSensorLinkState(sensorId);
        var enable = currentState != DeviceLinkState.Connected;
        var connection = EnsureConnectionWindow();
        _linkControlPending = true;
        UpdateConnectionIndicator();
        try
        {
            await connection.SetSensorLinkEnabledAsync(sensorId, enable);
            StatusText.Text = enable
                ? $"Датчик {sensorId} подтвердил восстановление телеметрии."
                : $"Датчик {sensorId} подтвердил отключение телеметрии.";
        }
        catch (Exception exception)
        {
            StatusText.Text = $"Не удалось переключить связь с датчиком {sensorId}: {exception.Message}";
            connection.ReportDiagnostic($"Ошибка управления связью датчика {sensorId}: {exception.Message}");
        }
        finally
        {
            _linkControlPending = false;
            UpdateConnectionIndicator();
        }
    }

    private void LoadSceneLayers(IEnumerable<SceneLayer> layers)
    {
        DisposeScene();
        foreach (var layer in layers.Where(item => _objectTrash?.IsUnavailable(item.Id) != true))
        {
            var svg = new SKSvg();
            try
            {
                using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(layer.SvgText));
                var picture = svg.Load(stream);
                if (picture is null || picture.CullRect.Width <= 0 || picture.CullRect.Height <= 0)
                    throw new InvalidDataException($"Не удалось подготовить SVG-объект: {layer.RelativePath}");

                var displayName = _objectNames.TryGetValue(layer.Id, out var savedName) && !string.IsNullOrWhiteSpace(savedName)
                    ? savedName
                    : layer.DisplayName;

                _sceneObjects.Add(new SceneObjectState(
                    layer.Id, layer.RelativePath, displayName,
                    layer.Selectable, layer.HitBounds, svg, picture,
                    layer.IsUserCreated, layer.X, layer.Y, layer.Width, layer.Height, layer.UserDefinition,
                    layer.SvgText));
            }
            catch
            {
                svg.Dispose();
                throw;
            }
        }
    }

    private void RefreshLiveMeasurementObjects()
    {
        if (string.IsNullOrWhiteSpace(_projectRoot))
            return;

        var changed = false;
        foreach (var sceneObject in _sceneObjects.Where(item => item.IsUserCreated && item.UserDefinition is not null))
        {
            try
            {
                var definition = sceneObject.UserDefinition!;
                var svgText = SceneComposer.BuildUserObjectSvg(
                    definition, _projectRoot, AppContext.BaseDirectory,
                    MeasurementSourceCatalog.ResolveDisplayValue);
                if (string.Equals(sceneObject.RenderedSvgText, svgText, StringComparison.Ordinal))
                    continue;

                var nextSvg = new SKSvg();
                using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(svgText));
                var nextPicture = nextSvg.Load(stream);
                if (nextPicture is null || nextPicture.CullRect.Width <= 0 || nextPicture.CullRect.Height <= 0)
                {
                    nextSvg.Dispose();
                    continue;
                }

                sceneObject.ReplacePicture(nextSvg, nextPicture, svgText);
                changed = true;
            }
            catch (Exception exception)
            {
                Debug.WriteLine($"Не удалось обновить показание объекта {sceneObject.DisplayName}: {exception}");
            }
        }

        if (changed)
            SceneCanvas.InvalidateVisual();
    }

    private void BuildObjectTree()
    {
        ObjectTree.Items.Clear();
        foreach (var sceneObject in _sceneObjects.Where(item => item.Selectable))
        {
            var treeItem = new TreeViewItem
            {
                Header = sceneObject.DisplayName,
                Tag = sceneObject,
                IsSelected = false
            };
            sceneObject.TreeItem = treeItem;
            ObjectTree.Items.Add(treeItem);
        }
        SelectObject(null);
    }

    private void LoadObjectNames()
    {
        _objectNames.Clear();
        if (!File.Exists(_namesFilePath))
            return;

        using var document = JsonDocument.Parse(File.ReadAllText(_namesFilePath));
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Файл Data/object-names.json повреждён: ожидался JSON-объект.");

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"Название объекта {property.Name} в Data/object-names.json должно быть текстом.");
            var value = property.Value.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(value))
                _objectNames[property.Name] = value.Length > 80 ? value[..80] : value;
        }
    }

    private void RemoveUserObjectNames()
    {
        var removed = _objectNames.Keys
            .Where(key => key.StartsWith("User_", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (removed.Length == 0)
            return;

        foreach (var key in removed)
            _objectNames.Remove(key);
        SaveObjectNames();
    }

    private void SaveObjectNames()
    {
        var directory = Path.GetDirectoryName(_namesFilePath)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = _namesFilePath + ".tmp";
        var json = JsonSerializer.Serialize(_objectNames, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, _namesFilePath, true);
    }

    private void LoadSelectionShadowColor(string palettePath)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(palettePath));
        var root = document.RootElement;
        _canvasBackground = SKColor.Parse(root.GetProperty("background").GetProperty("canvas").GetString()!);
        _selectionShadow = SKColor.Parse(root.GetProperty("shadow").GetProperty("color").GetString()!);
        _resizeHandleColor = SKColor.Parse(root.GetProperty("user_objects").GetProperty("handle").GetString()!);
    }

    private static string FindProjectRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "energy_map_viewer.svg")))
                return current.FullName;

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Не найдена папка проекта с файлом energy_map_viewer.svg.");
    }

    private void SceneCanvas_PaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(_canvasBackground);

        var scaleX = e.Info.Width / SceneWidth;
        var scaleY = e.Info.Height / SceneHeight;

        canvas.Save();
        canvas.Scale(scaleX, scaleY);
        foreach (var sceneObject in _sceneObjects)
        {
            if (!ReferenceEquals(sceneObject, _selectedObject))
                DrawSceneObject(canvas, sceneObject);
        }

        if (_selectedObject is not null)
        {
            DrawRaisedObject(canvas, _selectedObject);
            if (_selectedObject.IsUserCreated)
                DrawResizeHandle(canvas, _selectedObject);
        }
        canvas.Restore();
    }

    private void DrawSceneObject(SKCanvas canvas, SceneObjectState sceneObject)
    {
        if (!sceneObject.IsUserCreated)
        {
            canvas.DrawPicture(sceneObject.Picture);
            return;
        }

        DrawUserPicture(canvas, sceneObject);
    }

    private static void DrawUserPicture(SKCanvas canvas, SceneObjectState sceneObject, SKPaint? paint = null)
    {
        // CullRect не обязан начинаться в точке (0, 0): после смены формы
        // его начало может сместиться. Учитываем смещение при переносе SVG
        // в прямоугольник объекта, иначе часть рисунка может уйти за его границы.
        var bounds = sceneObject.Picture.CullRect;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;

        var scaleX = sceneObject.Width / bounds.Width;
        var scaleY = sceneObject.Height / bounds.Height;

        canvas.Save();
        canvas.Translate(
            sceneObject.X - bounds.Left * scaleX,
            sceneObject.Y - bounds.Top * scaleY);
        canvas.Scale(scaleX, scaleY);
        canvas.DrawPicture(sceneObject.Picture, paint);
        canvas.Restore();
    }

    private void DrawRaisedObject(SKCanvas canvas, SceneObjectState sceneObject)
    {
        using var shadowFilter = SKColorFilter.CreateBlendMode(_selectionShadow, SKBlendMode.SrcIn);
        using var shadowPaint = new SKPaint
        {
            IsAntialias = true,
            ColorFilter = shadowFilter
        };

        // Силуэт остаётся в исходном положении, а сам объект приподнимается на 8 пикселей.
        if (sceneObject.IsUserCreated)
        {
            DrawUserPicture(canvas, sceneObject, shadowPaint);
            canvas.Save();
            canvas.Translate(-8, -8);
            DrawSceneObject(canvas, sceneObject);
            canvas.Restore();
        }
        else
        {
            canvas.DrawPicture(sceneObject.Picture, shadowPaint);
            canvas.Save();
            canvas.Translate(-8, -8);
            canvas.DrawPicture(sceneObject.Picture);
            canvas.Restore();
        }
    }

    private void DrawResizeHandle(SKCanvas canvas, SceneObjectState sceneObject)
    {
        using var fill = new SKPaint { Color = _resizeHandleColor, IsAntialias = true, Style = SKPaintStyle.Fill };
        using var outline = new SKPaint { Color = _selectionShadow, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2 };
        var handle = new SKRect(
            sceneObject.X + sceneObject.Width - 7,
            sceneObject.Y + sceneObject.Height - 7,
            sceneObject.X + sceneObject.Width + 7,
            sceneObject.Y + sceneObject.Height + 7);
        canvas.DrawRect(handle, fill);
        canvas.DrawRect(handle, outline);
    }

    private Point GetScenePoint(MouseEventArgs e)
    {
        var position = e.GetPosition(SceneCanvas);
        return new Point(
            position.X / SceneCanvas.ActualWidth * SceneWidth,
            position.Y / SceneCanvas.ActualHeight * SceneHeight);
    }

    private void SceneCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_sceneObjects.Count == 0 || SceneCanvas.ActualWidth <= 0 || SceneCanvas.ActualHeight <= 0)
            return;

        var point = GetScenePoint(e);
        var sceneX = (float)point.X;
        var sceneY = (float)point.Y;

        if (_selectedObject is { IsUserCreated: true } selected)
        {
            var handle = new SKRect(
                selected.X + selected.Width - 12,
                selected.Y + selected.Height - 12,
                selected.X + selected.Width + 12,
                selected.Y + selected.Height + 12);
            if (handle.Contains(sceneX, sceneY))
            {
                BeginObjectTransform(selected, point, true);
                e.Handled = true;
                return;
            }
        }

        var hit = _sceneObjects
            .Where(item => item.Selectable &&
                (item.IsUserCreated
                    ? new SKRect(item.X, item.Y, item.X + item.Width, item.Y + item.Height).Contains(sceneX, sceneY)
                    : item.HitBounds.Any(bounds => bounds.Contains(sceneX, sceneY))))
            .OrderByDescending(item => item.IsUserCreated ? 3 :
                item.RelativePath.Contains("Energy_Flow_", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenByDescending(item => _sceneObjects.IndexOf(item))
            .FirstOrDefault();

        if (hit is null)
            return;

        SelectObject(hit);
        if (hit.IsUserCreated)
            BeginObjectTransform(hit, point, false);
        e.Handled = true;
    }

    private void BeginObjectTransform(SceneObjectState sceneObject, Point point, bool resize)
    {
        _dragObject = sceneObject;
        _dragStart = point;
        _dragStartX = sceneObject.X;
        _dragStartY = sceneObject.Y;
        _dragStartWidth = sceneObject.Width;
        _dragStartHeight = sceneObject.Height;
        _resizingObject = resize;
        SceneCanvas.CaptureMouse();
    }

    private void SceneCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragObject is null || e.LeftButton != MouseButtonState.Pressed ||
            SceneCanvas.ActualWidth <= 0 || SceneCanvas.ActualHeight <= 0)
            return;

        var point = GetScenePoint(e);
        var dx = (float)(point.X - _dragStart.X);
        var dy = (float)(point.Y - _dragStart.Y);
        if (_resizingObject)
        {
            _dragObject.Width = Math.Clamp(_dragStartWidth + dx, 40, SceneWidth - _dragObject.X);
            _dragObject.Height = Math.Clamp(_dragStartHeight + dy, 32, SceneHeight - _dragObject.Y);
        }
        else
        {
            _dragObject.X = Math.Clamp(_dragStartX + dx, 0, SceneWidth - _dragObject.Width);
            _dragObject.Y = Math.Clamp(_dragStartY + dy, 0, SceneHeight - _dragObject.Height);
        }
        _dragObject.UpdateHitBounds();
        SceneCanvas.InvalidateVisual();
    }

    private void SceneCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragObject is null)
            return;

        var changed = _dragObject;
        _dragObject = null;
        SceneCanvas.ReleaseMouseCapture();
        try
        {
            var definition = changed.UserDefinition
                ?? throw new InvalidDataException("Не найдены настройки пользовательского объекта.");
            definition.X = changed.X;
            definition.Y = changed.Y;
            definition.Width = changed.Width;
            definition.Height = changed.Height;
            _userObjects?.Save(definition);
            changed.Height = definition.Height;
            changed.UpdateHitBounds();
            changed.UserDefinition = definition;
            StatusText.Text = $"Положение и размер сохранены: {changed.DisplayName}";
        }
        catch (Exception exception)
        {
            changed.X = _dragStartX;
            changed.Y = _dragStartY;
            changed.Width = _dragStartWidth;
            changed.Height = _dragStartHeight;
            if (changed.UserDefinition is not null)
            {
                changed.UserDefinition.X = _dragStartX;
                changed.UserDefinition.Y = _dragStartY;
                changed.UserDefinition.Width = _dragStartWidth;
                changed.UserDefinition.Height = _dragStartHeight;
            }
            changed.UpdateHitBounds();
            SystemDialog.Show(this, "Не удалось сохранить положение объекта:" + Environment.NewLine + exception.Message,
                "Solar Power Plant", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _resizingObject = false;
            SceneCanvas.InvalidateVisual();
        }
        e.Handled = true;
    }

    private void SelectObject(SceneObjectState? sceneObject)
    {
        _selectedObject = sceneObject;
        if (sceneObject is null)
        {
            ObjectDetailsPanel.Visibility = Visibility.Collapsed;
            SelectedObjectName.Text = string.Empty;
            ObjectNameInput.Text = string.Empty;
        }
        else
        {
            ObjectDetailsPanel.Visibility = Visibility.Visible;
            SelectedObjectName.Text = sceneObject.DisplayName;
            ObjectNameInput.Text = sceneObject.DisplayName;
            StatusText.Text = $"Выбран объект: {sceneObject.DisplayName}";
            if (sceneObject.TreeItem is not null && !sceneObject.TreeItem.IsSelected)
                sceneObject.TreeItem.IsSelected = true;
        }

        SceneCanvas.InvalidateVisual();
    }

    private void ObjectTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is TreeViewItem { Tag: SceneObjectState sceneObject })
            SelectObject(sceneObject);
    }

    private void RenameObject_Click(object sender, RoutedEventArgs e) => RenameSelectedObject();

    private void ObjectNameInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            RenameSelectedObject();
            e.Handled = true;
        }
    }

    private void RenameSelectedObject()
    {
        if (_selectedObject is null)
            return;

        var newName = ObjectNameInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(newName))
        {
            SystemDialog.Show(this, "Название не может быть пустым.", "Переименование объекта",
                MessageBoxButton.OK, MessageBoxImage.Information);
            ObjectNameInput.Text = _selectedObject.DisplayName;
            return;
        }

        if (newName.Length > 80)
            newName = newName[..80];

        var previousName = _selectedObject.DisplayName;
        var hadPreviousSavedName = _objectNames.TryGetValue(_selectedObject.Id, out var previousSavedName);

        _selectedObject.DisplayName = newName;
        _objectNames[_selectedObject.Id] = newName;
        if (_selectedObject.TreeItem is not null)
            _selectedObject.TreeItem.Header = newName;
        SelectedObjectName.Text = newName;
        ObjectNameInput.Text = newName;

        try
        {
            if (_selectedObject.IsUserCreated && _selectedObject.UserDefinition is not null)
            {
                _selectedObject.UserDefinition.Name = newName;
                _userObjects?.Save(_selectedObject.UserDefinition);
            }
            SaveObjectNames();
            StatusText.Text = $"Объект переименован: {newName}";
        }
        catch (Exception exception)
        {
            if (_selectedObject.IsUserCreated && _selectedObject.UserDefinition is not null)
            {
                _selectedObject.UserDefinition.Name = previousName;
                try { _userObjects?.Save(_selectedObject.UserDefinition); } catch { }
            }
            _selectedObject.DisplayName = previousName;
            if (hadPreviousSavedName)
                _objectNames[_selectedObject.Id] = previousSavedName!;
            else
                _objectNames.Remove(_selectedObject.Id);
            if (_selectedObject.TreeItem is not null)
                _selectedObject.TreeItem.Header = previousName;
            SelectedObjectName.Text = previousName;
            ObjectNameInput.Text = previousName;

            SystemDialog.Show(this, "Не удалось сохранить название объекта рядом с программой:" +
                            Environment.NewLine + exception.Message,
                "Solar Power Plant", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DisposeScene()
    {
        foreach (var sceneObject in _sceneObjects)
            sceneObject.Svg.Dispose();
        _sceneObjects.Clear();
        _selectedObject = null;
    }

    private void AddObject_Click(object sender, RoutedEventArgs e)
    {
        if (_userObjects is null)
            return;

        try
        {
            var definition = _userObjects.CreateDefault();
            var window = new ObjectEditorWindow(definition, true) { Owner = this };
            if (window.ShowDialog() != true || window.Result is null)
                return;

            _userObjects.Save(window.Result);
            ReloadScene();
            SelectObject(_sceneObjects.FirstOrDefault(item => item.Id == window.Result.Id));
            StatusText.Text = $"Добавлен объект: {window.Result.Name}";
        }
        catch (Exception exception)
        {
            SystemDialog.Show(this, "Не удалось открыть редактор или создать объект:" +
                            Environment.NewLine + exception.Message,
                "Solar Power Plant", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void EditSelectedObject_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedObject is not { IsUserCreated: true, UserDefinition: not null } selected || _userObjects is null)
        {
            SystemDialog.Show(this, "Редактировать параметры можно у пользовательских объектов. Для штатных объектов доступно переименование.",
                "Solar Power Plant", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var copy = new UserObjectDefinition
        {
            Id = selected.UserDefinition.Id,
            Type = selected.UserDefinition.Type,
            Name = selected.UserDefinition.Name,
            Text = selected.UserDefinition.Text,
            Value = selected.UserDefinition.Value,
            Unit = selected.UserDefinition.Unit,
            Measurements = selected.UserDefinition.Measurements?.Select(
                item => new MeasurementDefinition { Value = item.Value, Unit = item.Unit, SourceKey = item.SourceKey })
                .ToList() ?? new List<MeasurementDefinition>(),
            // Используем фактическую геометрию элемента сцены: после перемещения
            // или изменения размера она является актуальным источником координат.
            X = selected.X,
            Y = selected.Y,
            Width = selected.Width,
            Height = selected.Height,
            ColorTheme = selected.UserDefinition.ColorTheme,
            Shape = selected.UserDefinition.Shape,
            BackgroundMode = selected.UserDefinition.BackgroundMode,
            TextFontSize = selected.UserDefinition.TextFontSize,
            ValueFontSize = selected.UserDefinition.ValueFontSize,
            UnitFontSize = selected.UserDefinition.UnitFontSize,
            LineSpacingPercent = selected.UserDefinition.LineSpacingPercent,
            ZIndex = selected.UserDefinition.ZIndex
        };
        var window = new ObjectEditorWindow(copy, false) { Owner = this };
        if (window.ShowDialog() != true || window.Result is null)
            return;

        try
        {
            _userObjects.Save(window.Result);
            _objectNames[window.Result.Id] = window.Result.Name;
            SaveObjectNames();
            ReloadScene();
            SelectObject(_sceneObjects.FirstOrDefault(item => item.Id == window.Result.Id));
            StatusText.Text = $"Объект изменён: {window.Result.Name}";
        }
        catch (Exception exception)
        {
            SystemDialog.Show(this, "Не удалось сохранить объект:" + Environment.NewLine + exception.Message,
                "Solar Power Plant", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RefreshScene_Click(object sender, RoutedEventArgs e) => ReloadScene();

    private void ReloadScene()
    {
        if (string.IsNullOrWhiteSpace(_projectRoot))
            return;

        try
        {
            var layers = SceneComposer.BuildLayers(_projectRoot, AppContext.BaseDirectory, MeasurementSourceCatalog.ResolveDisplayValue);
            LoadSceneLayers(layers);
            BuildObjectTree();
            SceneCanvas.InvalidateVisual();
            StatusText.Text = $"Сцена обновлена  |  Объектов: {_sceneObjects.Count}";
        }
        catch (Exception exception)
        {
            SystemDialog.Show(this, "Не удалось обновить сцену:" + Environment.NewLine + exception.Message,
                "Solar Power Plant", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DeleteSelectedObject_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedObject is null || _objectTrash is null)
            return;

        var selected = _selectedObject;
        try
        {
            _objectTrash.MoveToTrash(selected.Id, selected.DisplayName, selected.RelativePath, selected.IsUserCreated);
            ReloadScene();
            StatusText.Text = $"Объект перемещён в корзину: {selected.DisplayName}";
        }
        catch (Exception exception)
        {
            SystemDialog.Show(this, "Не удалось переместить объект в корзину:" +
                            Environment.NewLine + exception.Message,
                "Solar Power Plant", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenTrash_Click(object sender, RoutedEventArgs e)
    {
        if (_objectTrash is null)
            return;

        var window = new ObjectTrashWindow(_objectTrash) { Owner = this };
        window.ShowDialog();
        ReloadScene();
    }

    private void FitScene_Click(object sender, RoutedEventArgs e) => SceneCanvas.InvalidateVisual();

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void ProjectInfo_Click(object sender, RoutedEventArgs e)
    {
        SystemDialog.Show(this, _projectRoot, "Папка проекта", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private ConnectionWindow EnsureConnectionWindow()
    {
        if (_connectionWindow is null)
        {
            _connectionWindow = new ConnectionWindow { Owner = this };
            _connectionWindow.Closed += (_, _) => _connectionWindow = null;
        }

        var connection = _connectionWindow!;
        _diagnosticsView ??= new ConnectionDiagnosticsView(connection, () =>
        {
            if (!connection.IsVisible)
                connection.Show();
            connection.Activate();
        });

        return connection;
    }

    private async void ConnectionStatusButton_Click(object sender, RoutedEventArgs e)
    {
        var connection = EnsureConnectionWindow();

        // Кнопка индикатора только переключает соединение.
        // Настройки подключения открываются отдельно через меню или панель диагностики.
        await connection.ToggleConnectionAsync();
        UpdateConnectionIndicator();
    }

    private void Connections_Click(object sender, RoutedEventArgs e)
    {
        var connection = EnsureConnectionWindow();
        if (!connection.IsVisible)
            connection.Show();
        connection.Activate();
    }

    private void OpenDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        EnsureConnectionWindow();
        ConnectionDiagnosticsHost.Content = _diagnosticsView!;
        SceneCanvas.Visibility = Visibility.Collapsed;
        ConnectionDiagnosticsHost.Visibility = Visibility.Visible;
        SceneNavigationPanel.Visibility = Visibility.Collapsed;
        SceneDivider.Visibility = Visibility.Collapsed;
        MainContentGrid.ColumnDefinitions[0].Width = new GridLength(0);
        MainContentGrid.ColumnDefinitions[1].Width = new GridLength(0);
        MainContentGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
        StatusText.Text = "Связь с устройствами — журнал обмена и диагностика";
    }

    private void ShowEnergyScheme_Click(object sender, RoutedEventArgs e)
    {
        ConnectionDiagnosticsHost.Visibility = Visibility.Collapsed;
        SceneCanvas.Visibility = Visibility.Visible;
        SceneNavigationPanel.Visibility = Visibility.Visible;
        SceneDivider.Visibility = Visibility.Visible;
        MainContentGrid.ColumnDefinitions[0].Width = new GridLength(260);
        MainContentGrid.ColumnDefinitions[1].Width = new GridLength(5);
        MainContentGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
        StatusText.Text = $"Энергетическая схема  |  Объектов: {_sceneObjects.Count}";
    }

    private void CorrectReadings_Click(object sender, RoutedEventArgs e)
    {
        var connection = EnsureConnectionWindow();
        var window = new MeasurementCorrectionWindow(connection) { Owner = this };
        window.ShowDialog();
    }

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        var window = new UpdateWindow { Owner = this };
        window.ShowDialog();
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        SystemDialog.Show(this, 
            "Solar Power Plant\nПросмотр энергетической схемы дома.\nГрафика собрана из независимых SVG-объектов.",
            "О программе",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private sealed class SceneObjectState(
        string id,
        string relativePath,
        string displayName,
        bool selectable,
        IReadOnlyList<SKRect> hitBounds,
        SKSvg svg,
        SKPicture picture,
        bool isUserCreated,
        float x,
        float y,
        float width,
        float height,
        UserObjectDefinition? userDefinition,
        string renderedSvgText)
    {
        public string Id { get; } = id;
        public string RelativePath { get; } = relativePath;
        public string DisplayName { get; set; } = displayName;
        public bool Selectable { get; } = selectable;
        public IReadOnlyList<SKRect> HitBounds { get; private set; } = hitBounds;
        public SKSvg Svg { get; private set; } = svg;
        public SKPicture Picture { get; private set; } = picture;
        public string RenderedSvgText { get; private set; } = renderedSvgText;
        public bool IsUserCreated { get; } = isUserCreated;
        public float X { get; set; } = x;
        public float Y { get; set; } = y;
        public float Width { get; set; } = width;
        public float Height { get; set; } = height;
        public UserObjectDefinition? UserDefinition { get; set; } = userDefinition;
        public TreeViewItem? TreeItem { get; set; }

        public void ReplacePicture(SKSvg svg, SKPicture picture, string svgText)
        {
            var previous = Svg;
            Svg = svg;
            Picture = picture;
            RenderedSvgText = svgText;
            previous.Dispose();
        }

        public void UpdateHitBounds()
        {
            if (IsUserCreated)
                HitBounds = new[] { new SKRect(X, Y, X + Width, Y + Height) };
        }
    }
}
