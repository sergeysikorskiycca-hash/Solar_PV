using System;
using System.IO;
using System.Runtime.Serialization.Json;
using VisualAppBuilder.Models;

namespace VisualAppBuilder.Services
{
    public static class ProjectStorage
    {
        public static void Save(ProjectDocument project, string path)
        {
            if (project == null) throw new ArgumentNullException("project");
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Не задан путь проекта.", "path");

            var directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);

            project.SchemaVersion = 2;
            var serializer = new DataContractJsonSerializer(typeof(ProjectDocument));
            var temporaryPath = path + ".tmp";
            var backupPath = path + ".bak";

            using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                serializer.WriteObject(stream, project);
                stream.Flush(true);
            }

            if (File.Exists(path))
            {
                if (File.Exists(backupPath)) File.Delete(backupPath);
                File.Replace(temporaryPath, path, backupPath);
            }
            else
            {
                File.Move(temporaryPath, path);
            }
        }

        public static ProjectDocument Load(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Файл проекта не найден.", path);
            var serializer = new DataContractJsonSerializer(typeof(ProjectDocument));
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var project = serializer.ReadObject(stream) as ProjectDocument;
                if (project == null) throw new InvalidDataException("Файл не содержит проект Visual App Builder.");
                if (project.Elements == null) project.Elements = new System.Collections.Generic.List<DesignElement>();

                // Schema v1 did not store the design surface size.
                if (project.CanvasWidth < 320 || project.CanvasWidth > 4000) project.CanvasWidth = 800;
                if (project.CanvasHeight < 240 || project.CanvasHeight > 3000) project.CanvasHeight = 500;
                if (project.SchemaVersion < 2) project.SchemaVersion = 2;
                return project;
            }
        }
    }
}