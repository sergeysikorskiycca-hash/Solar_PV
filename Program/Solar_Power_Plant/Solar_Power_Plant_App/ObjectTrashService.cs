using System.IO;
using System.Text.Json;

namespace SolarPowerPlant;

internal sealed record TrashEntry(
    string Id,
    string DisplayName,
    string RelativePath,
    bool IsUserCreated,
    DateTime DeletedAtUtc);

internal sealed class ObjectTrashState
{
    public List<TrashEntry> Trash { get; set; } = [];
    public HashSet<string> PermanentlyDeleted { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

internal sealed class ObjectTrashService
{
    private readonly string _projectRoot;
    private readonly string _objectsRoot;
    private readonly string _statePath;
    private readonly string _cleanupMarkerPath;
    private readonly UserObjectService _userObjects;
    private readonly ObjectTrashState _state;

    public ObjectTrashService(string projectRoot, string dataRoot)
    {
        _projectRoot = Path.GetFullPath(projectRoot);
        _objectsRoot = Path.GetFullPath(Path.Combine(_projectRoot, "Objects"));
        Directory.CreateDirectory(dataRoot);
        _statePath = Path.Combine(dataRoot, "objects-state.json");
        _cleanupMarkerPath = Path.Combine(dataRoot, "universal-indicator-migration-v1.done");
        _userObjects = new UserObjectService(_projectRoot, dataRoot);
        _state = LoadState();
    }

    public void ResetToOriginalScene()
    {
        if (File.Exists(_cleanupMarkerPath))
            return;

        // Однократная миграция: удаляем все ранее созданные объекты, но не новые индикаторы.
        // Удаляем все дополнительные пользовательские объекты и очищаем
        // отметки удаления штатных элементов исходного рисунка.
        var objectsDirectory = Path.Combine(_projectRoot, "Objects");
        if (Directory.Exists(objectsDirectory))
        {
            foreach (var file in Directory.EnumerateFiles(objectsDirectory, "User_*.svg"))
                File.Delete(file);
        }

        var metadataDirectory = Path.Combine(Path.GetDirectoryName(_statePath)!, "UserObjects");
        if (Directory.Exists(metadataDirectory))
        {
            foreach (var file in Directory.EnumerateFiles(metadataDirectory, "User_*.json"))
                File.Delete(file);
        }

        _state.Trash.Clear();
        _state.PermanentlyDeleted.Clear();
        SaveState();
        File.WriteAllText(_cleanupMarkerPath, DateTime.UtcNow.ToString("O"));
    }

    public IReadOnlyList<TrashEntry> GetTrashedItems() =>
        _state.Trash.OrderByDescending(item => item.DeletedAtUtc).ToArray();

    public bool IsUnavailable(string id) =>
        _state.PermanentlyDeleted.Contains(id) ||
        _state.Trash.Any(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    public void MoveToTrash(string id, string displayName, string relativePath, bool isUserCreated)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("У объекта отсутствует идентификатор.", nameof(id));
        if (_state.PermanentlyDeleted.Contains(id))
            throw new InvalidOperationException("Этот объект уже удалён окончательно.");
        if (_state.Trash.Any(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase)))
            return;

        ValidateProjectRelativePath(relativePath);
        _state.Trash.Add(new TrashEntry(
            id,
            string.IsNullOrWhiteSpace(displayName) ? id : displayName.Trim(),
            relativePath.Replace('\\', '/'),
            isUserCreated,
            DateTime.UtcNow));
        SaveState();
    }

    public void Restore(string id)
    {
        var item = _state.Trash.FirstOrDefault(entry =>
            string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase));
        if (item is null)
            return;

        if (item.IsUserCreated)
        {
            var svgPath = ValidateUserObjectPath(item.RelativePath);
            if (!File.Exists(svgPath) || !_userObjects.HasMetadata(item.Id))
                throw new InvalidDataException("Файлы пользовательского объекта отсутствуют или уже удалены; восстановить его нельзя.");
        }

        _state.Trash.Remove(item);
        SaveState();
    }

    public void DeletePermanently(string id)
    {
        var item = _state.Trash.FirstOrDefault(entry =>
            string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase));
        if (item is null)
            return;

        if (item.IsUserCreated)
        {
            string filePath = ValidateUserObjectPath(item.RelativePath);
            _userObjects.DeletePermanently(item.Id);
            if (File.Exists(filePath))
                File.Delete(filePath);
        }
        else
        {
            // Штатные SVG остаются частью приложения; удаляется только пользовательская запись объекта.
            _state.PermanentlyDeleted.Add(item.Id);
        }

        _state.Trash.Remove(item);
        SaveState();
    }

    public void EmptyTrash()
    {
        foreach (var item in _state.Trash.ToArray())
            DeletePermanently(item.Id);
    }

    private ObjectTrashState LoadState()
    {
        if (!File.Exists(_statePath))
            return new ObjectTrashState();

        var state = JsonSerializer.Deserialize<ObjectTrashState>(File.ReadAllText(_statePath));
        if (state is null)
            throw new InvalidDataException("Файл Data/objects-state.json пуст или повреждён.");

        state.Trash ??= [];
        state.PermanentlyDeleted ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return state;
    }

    private void SaveState()
    {
        var temporaryPath = _statePath + ".tmp";
        var json = JsonSerializer.Serialize(_state, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, _statePath, true);
    }

    private void ValidateProjectRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            throw new InvalidDataException("Путь объекта должен быть относительным.");

        string fullPath = Path.GetFullPath(Path.Combine(_projectRoot, relativePath));
        string relative = Path.GetRelativePath(_projectRoot, fullPath);
        if (relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(relative))
            throw new InvalidDataException("Путь объекта выходит за пределы папки проекта.");
    }

    private string ValidateUserObjectPath(string relativePath)
    {
        ValidateProjectRelativePath(relativePath);
        string fileName = Path.GetFileName(relativePath);
        if (!fileName.StartsWith("User_", StringComparison.OrdinalIgnoreCase) ||
            !fileName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFullPath(Path.Combine(_projectRoot, relativePath)),
                Path.GetFullPath(Path.Combine(_objectsRoot, fileName)),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Окончательно удалять разрешено только пользовательские SVG-файлы User_*.svg из Objects.");

        return Path.Combine(_objectsRoot, fileName);
    }
}
