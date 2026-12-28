using System;
using System.Collections.Generic;
using System.Linq;
using VisualAppBuilder.Models;

namespace VisualAppBuilder.Services
{
    public static class ProjectValidator
    {
        private static readonly string[] SupportedTypes = { "Label", "Button", "TextBox", "ListBox" };

        public static List<string> Validate(ProjectDocument project)
        {
            var errors = new List<string>();
            if (project == null)
            {
                errors.Add("Проект не загружен.");
                return errors;
            }

            if (project.SchemaVersion != 1)
                errors.Add("Неподдерживаемая версия схемы проекта: " + project.SchemaVersion + ".");
            if (string.IsNullOrWhiteSpace(project.ProjectId))
                errors.Add("У проекта отсутствует постоянный ProjectId.");
            if (string.IsNullOrWhiteSpace(project.Name))
                errors.Add("У проекта отсутствует название.");
            if (project.Elements == null)
            {
                errors.Add("Список компонентов не создан.");
                return errors;
            }

            var duplicateIds = project.Elements
                .Where(x => x != null && !string.IsNullOrWhiteSpace(x.Id))
                .GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1);
            foreach (var group in duplicateIds)
                errors.Add("Повторяется ID компонента: " + group.Key + ".");

            var duplicateNames = project.Elements
                .Where(x => x != null && !string.IsNullOrWhiteSpace(x.Name))
                .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1);
            foreach (var group in duplicateNames)
                errors.Add("Повторяется имя компонента: " + group.Key + ".");

            for (var i = 0; i < project.Elements.Count; i++)
            {
                var element = project.Elements[i];
                if (element == null)
                {
                    errors.Add("Компонент с индексом " + i + " пуст.");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(element.Id))
                    errors.Add("У компонента " + i + " отсутствует ID.");
                if (string.IsNullOrWhiteSpace(element.Name))
                    errors.Add("У компонента " + i + " отсутствует имя.");
                if (!SupportedTypes.Contains(element.Type ?? string.Empty))
                    errors.Add("Неизвестный тип компонента у " + element.Name + ": " + element.Type + ".");
                if (double.IsNaN(element.X) || double.IsInfinity(element.X) ||
                    double.IsNaN(element.Y) || double.IsInfinity(element.Y))
                    errors.Add("Некорректные координаты у " + element.Name + ".");
                if (double.IsNaN(element.Width) || double.IsInfinity(element.Width) ||
                    double.IsNaN(element.Height) || double.IsInfinity(element.Height) ||
                    element.Width < 10 || element.Height < 10 ||
                    element.Width > 2000 || element.Height > 2000)
                    errors.Add("Некорректные размеры у " + element.Name + ".");
            }

            return errors;
        }
    }
}
