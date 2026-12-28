using System;
using System.Linq;
using VisualAppBuilder.Models;

namespace VisualAppBuilder.Services
{
    internal sealed class AddElementCommand : IProjectCommand
    {
        private readonly DesignElement _element;
        private readonly int _index;

        public AddElementCommand(DesignElement element, int index)
        {
            _element = Clone(element);
            _index = index;
        }

        public string Description { get { return "Добавить " + _element.Name; } }

        public void Execute(ProjectDocument project)
        {
            RemoveById(project, _element.Id);
            project.Elements.Insert(Math.Max(0, Math.Min(_index, project.Elements.Count)), Clone(_element));
        }

        public void Undo(ProjectDocument project)
        {
            RemoveById(project, _element.Id);
        }

        private static void RemoveById(ProjectDocument project, string id)
        {
            var existing = project.Elements.FirstOrDefault(x => x.Id == id);
            if (existing != null) project.Elements.Remove(existing);
        }

        private static DesignElement Clone(DesignElement source)
        {
            return new DesignElement
            {
                Id = source.Id, Type = source.Type, Name = source.Name, Text = source.Text,
                X = source.X, Y = source.Y, Width = source.Width, Height = source.Height,
                Foreground = source.Foreground, Background = source.Background
            };
        }
    }

    internal sealed class RemoveElementCommand : IProjectCommand
    {
        private readonly DesignElement _element;
        private readonly int _index;

        public RemoveElementCommand(DesignElement element, int index)
        {
            _element = Clone(element);
            _index = index;
        }

        public string Description { get { return "Удалить " + _element.Name; } }

        public void Execute(ProjectDocument project)
        {
            var existing = project.Elements.FirstOrDefault(x => x.Id == _element.Id);
            if (existing != null) project.Elements.Remove(existing);
        }

        public void Undo(ProjectDocument project)
        {
            var existing = project.Elements.FirstOrDefault(x => x.Id == _element.Id);
            if (existing == null)
                project.Elements.Insert(Math.Max(0, Math.Min(_index, project.Elements.Count)), Clone(_element));
        }

        private static DesignElement Clone(DesignElement source)
        {
            return new DesignElement
            {
                Id = source.Id, Type = source.Type, Name = source.Name, Text = source.Text,
                X = source.X, Y = source.Y, Width = source.Width, Height = source.Height,
                Foreground = source.Foreground, Background = source.Background
            };
        }
    }

    internal sealed class UpdateElementCommand : IProjectCommand
    {
        private readonly DesignElement _before;
        private readonly DesignElement _after;

        public UpdateElementCommand(DesignElement before, DesignElement after)
        {
            _before = Clone(before);
            _after = Clone(after);
        }

        public string Description { get { return "Изменить " + _after.Name; } }

        public void Execute(ProjectDocument project)
        {
            Apply(project, _after);
        }

        public void Undo(ProjectDocument project)
        {
            Apply(project, _before);
        }

        private static void Apply(ProjectDocument project, DesignElement value)
        {
            var target = project.Elements.FirstOrDefault(x => x.Id == value.Id);
            if (target == null) return;
            target.Type = value.Type;
            target.Name = value.Name;
            target.Text = value.Text;
            target.X = value.X;
            target.Y = value.Y;
            target.Width = value.Width;
            target.Height = value.Height;
            target.Foreground = value.Foreground;
            target.Background = value.Background;
        }

        private static DesignElement Clone(DesignElement source)
        {
            return new DesignElement
            {
                Id = source.Id, Type = source.Type, Name = source.Name, Text = source.Text,
                X = source.X, Y = source.Y, Width = source.Width, Height = source.Height,
                Foreground = source.Foreground, Background = source.Background
            };
        }
    }

    internal sealed class MoveElementCommand : IProjectCommand
    {
        private readonly string _id;
        private readonly double _fromX;
        private readonly double _fromY;
        private readonly double _toX;
        private readonly double _toY;

        public MoveElementCommand(string id, double fromX, double fromY, double toX, double toY)
        {
            _id = id;
            _fromX = fromX;
            _fromY = fromY;
            _toX = toX;
            _toY = toY;
        }

        public string Description { get { return "Переместить элемент"; } }

        public void Execute(ProjectDocument project)
        {
            SetPosition(project, _toX, _toY);
        }

        public void Undo(ProjectDocument project)
        {
            SetPosition(project, _fromX, _fromY);
        }

        private void SetPosition(ProjectDocument project, double x, double y)
        {
            var target = project.Elements.FirstOrDefault(element => element.Id == _id);
            if (target == null) return;
            target.X = x;
            target.Y = y;
        }
    }
}
