using System.Collections.Generic;
using VisualAppBuilder.Models;

namespace VisualAppBuilder.Services
{
    public interface IProjectCommand
    {
        string Description { get; }
        void Execute(ProjectDocument project);
        void Undo(ProjectDocument project);
    }

    public sealed class ProjectCommandManager
    {
        private readonly List<IProjectCommand> _history = new List<IProjectCommand>();
        private int _index;
        private int _saveIndex;

        public bool CanUndo { get { return _index > 0; } }
        public bool CanRedo { get { return _index < _history.Count; } }
        public bool IsDirty { get { return _index != _saveIndex; } }

        public void Execute(IProjectCommand command, ProjectDocument project)
        {
            command.Execute(project);
            RecordExecuted(command);
        }

        public void RecordExecuted(IProjectCommand command)
        {
            if (_index < _history.Count)
            {
                _history.RemoveRange(_index, _history.Count - _index);
                if (_saveIndex > _index) _saveIndex = -1;
            }
            _history.Add(command);
            _index++;
        }

        public bool Undo(ProjectDocument project)
        {
            if (!CanUndo) return false;
            _history[_index - 1].Undo(project);
            _index--;
            return true;
        }

        public bool Redo(ProjectDocument project)
        {
            if (!CanRedo) return false;
            _history[_index].Execute(project);
            _index++;
            return true;
        }

        public void MarkSaved()
        {
            _saveIndex = _index;
        }

        public void MarkDirtyOnLoad()
        {
            _saveIndex = -1;
        }

        public void Clear()
        {
            _history.Clear();
            _index = 0;
            _saveIndex = 0;
        }
    }
}
