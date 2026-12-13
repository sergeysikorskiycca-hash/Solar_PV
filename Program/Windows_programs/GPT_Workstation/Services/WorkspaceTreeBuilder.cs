using System.IO;
using System.Windows.Controls;

namespace GPTWorkstation.Services;

public static class WorkspaceTreeBuilder
{
    private static readonly HashSet<string> HiddenDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".idea", "bin", "obj", "node_modules", ".venv", "venv", "packages"
    };

    public static void Populate(TreeView tree, string root)
    {
        tree.Items.Clear();
        if (!Directory.Exists(root)) return;
        var rootNode = CreateDirectoryNode(new DirectoryInfo(root), 0);
        rootNode.IsExpanded = true;
        tree.Items.Add(rootNode);
    }

    private static TreeViewItem CreateDirectoryNode(DirectoryInfo directory, int depth)
    {
        var node = new TreeViewItem { Header = directory.Name, Tag = directory.FullName };

        if (depth < 3)
        {
            try
            {
                foreach (DirectoryInfo child in directory.EnumerateDirectories()
                             .Where(d => !HiddenDirectories.Contains(d.Name))
                             .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                             .Take(120))
                {
                    if ((child.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    node.Items.Add(CreateDirectoryNode(child, depth + 1));
                }
            }
            catch (Exception ex)
            {
                AppPaths.Log($"Не удалось прочитать каталог {directory.FullName}", ex);
            }
        }

        try
        {
            foreach (FileInfo file in directory.EnumerateFiles()
                         .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                         .Take(200))
                node.Items.Add(new TreeViewItem { Header = file.Name, Tag = file.FullName });
        }
        catch (Exception ex)
        {
            AppPaths.Log($"Не удалось прочитать файлы {directory.FullName}", ex);
        }

        return node;
    }
}
