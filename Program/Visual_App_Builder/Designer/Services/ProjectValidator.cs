using System;
using System.Collections.Generic;
using System.Linq;
using VisualAppBuilder.Models;

namespace VisualAppBuilder.Services
{
    public static class ProjectValidator
    {
        private static readonly string[] SupportedTypes =
        {
            "Label", "Button", "TextBox", "ListBox",
            "MenuVertical", "MenuHorizontal", "MenuDropDown"
        };

        public static List<string> Validate(ProjectDocument project)
        {
            var errors = new List<string>();
            if (project == null)
            {
                errors.Add("Проект не загружен.");
                return errors;
            }

            if (project.SchemaVersion != 2)
                errors.Add("Неподдерживаемая версия схемы проекта: " + project.SchemaVersion + ".");
            if (string.IsNullOrWhiteSpace(project.ProjectId))
                errors.Add("У проекта отсутствует постоянный ProjectId.");
            if (string.IsNullOrWhiteSpace(project.Name))
                errors.Add("У проекта отсутствует название.");
            if (double.IsNaN(project.CanvasWidth) || double.IsInfinity(project.CanvasWidth) ||
                project.CanvasWidth < 320 || project.CanvasWidth > 4000)
                errors.Add("Некорректная ширина рабочей области (допустимо 320–4000).");
            if (double.IsNaN(project.CanvasHeight) || double.IsInfinity(project.CanvasHeight) ||
                project.CanvasHeight < 240 || project.CanvasHeight > 3000)
                errors.Add("Некорректная высота рабочей области (допустимо 240–3000).");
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
                    double.IsNaN(element.Y) || double.IsInfinity(element.Y) ||
                    element.X < 0 || element.Y < 0)
                    errors.Add("Некорректные координаты у " + element.Name + ".");
                if (double.IsNaN(element.Width) || double.IsInfinity(element.Width) ||
                    double.IsNaN(element.Height) || double.IsInfinity(element.Height) ||
                    element.Width < 10 || element.Height < 10 ||
                    element.Width > 4000 || element.Height > 3000)
                    errors.Add("Некорректные размеры у " + element.Name + ".");
                if (!double.IsNaN(element.X) && !double.IsNaN(element.Width) &&
                    element.X + element.Width > project.CanvasWidth)
                    errors.Add("Компонент " + element.Name + " выходит за правую границу рабочей области.");
                if (!double.IsNaN(element.Y) && !double.IsNaN(element.Height) &&
                    element.Y + element.Height > project.CanvasHeight)
                    errors.Add("Компонент " + element.Name + " выходит за нижнюю границу рабочей области.");
            }

            return errors;
        }
    }
}