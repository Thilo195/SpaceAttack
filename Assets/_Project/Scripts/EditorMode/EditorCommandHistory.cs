using System;
using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.Core;

namespace VoxelStarship.EditorMode
{
    public interface IEditorCommand
    {
        string Description { get; }
        void Execute();
        void Undo();
    }

    public struct BlockPlacementEntry
    {
        public BlockDefinitionSO Definition;
        public Vector3Int Origin;
        public Int3 Rotation;
        public Color Color;
        public bool IsMirrored;
    }

    public struct BlockPaintEntry
    {
        public Vector3Int SampleCell;
        public Color OldColor;
        public Color NewColor;
    }

    public struct BlockCableEntry
    {
        public Vector3Int Cell;
        public CableTier OldTier;
        public CableTier NewTier;
    }

    public class PlaceBlocksCommand : IEditorCommand
    {
        private readonly ShipGrid _grid;
        private readonly List<BlockPlacementEntry> _entries;

        public string Description => _entries.Count > 1
            ? $"Place {_entries[0].Definition.DisplayName} (Mirrored)"
            : $"Place {_entries[0].Definition.DisplayName}";

        public PlaceBlocksCommand(ShipGrid grid, List<BlockPlacementEntry> entries)
        {
            _grid = grid;
            _entries = new List<BlockPlacementEntry>(entries);
        }

        public void Execute()
        {
            _grid.BeginBatchUpdate();
            try
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    BlockPlacementEntry e = _entries[i];
                    _grid.TryPlaceBlock(e.Definition, e.Origin, e.Rotation, e.Color, out _, e.IsMirrored);
                }
            }
            finally
            {
                _grid.EndBatchUpdate();
            }
        }

        public void Undo()
        {
            _grid.BeginBatchUpdate();
            try
            {
                for (int i = _entries.Count - 1; i >= 0; i--)
                {
                    Vector3Int sampleCell = GridMath.GetFirstOccupiedCell(_entries[i].Origin, _entries[i].Definition, _entries[i].Rotation);
                    _grid.RemoveBlockAt(sampleCell, _entries[i].Definition);
                }
            }
            finally
            {
                _grid.EndBatchUpdate();
            }
        }
    }

    public class DeleteBlocksCommand : IEditorCommand
    {
        private readonly ShipGrid _grid;
        private readonly List<BlockPlacementEntry> _snapshots;
        private readonly List<BlockCableEntry> _removedCables = new();

        public string Description => _snapshots.Count > 1
            ? $"Delete {_snapshots.Count} Blocks"
            : $"Delete {_snapshots[0].Definition.DisplayName}";

        public DeleteBlocksCommand(ShipGrid grid, List<PlacedBlockInstance> targets)
        {
            _grid = grid;
            _snapshots = new List<BlockPlacementEntry>(targets.Count);

            for (int i = 0; i < targets.Count; i++)
            {
                PlacedBlockInstance b = targets[i];
                if (b == null) continue;
                _snapshots.Add(new BlockPlacementEntry
                {
                    Definition = b.Definition,
                    Origin = b.Data.Position,
                    Rotation = b.Data.Rotation,
                    Color = b.Data.GetColor(),
                    IsMirrored = b.Data.IsMirrored
                });

                for (int c = 0; c < b.OccupiedCells.Length; c++)
                {
                    Vector3Int cell = b.OccupiedCells[c];
                    if (grid.TryGetCableAt(cell, out CableTier tier) && tier != CableTier.None)
                    {
                        _removedCables.Add(new BlockCableEntry { Cell = cell, OldTier = tier, NewTier = CableTier.None });
                    }
                }
            }
        }

        public void Execute()
        {
            _grid.BeginBatchUpdate();
            try
            {
                for (int i = 0; i < _snapshots.Count; i++)
                {
                    Vector3Int sampleCell = GridMath.GetFirstOccupiedCell(_snapshots[i].Origin, _snapshots[i].Definition, _snapshots[i].Rotation);
                    _grid.RemoveBlockAt(sampleCell, _snapshots[i].Definition);
                }
            }
            finally
            {
                _grid.EndBatchUpdate();
            }
        }

        public void Undo()
        {
            _grid.BeginBatchUpdate();
            try
            {
                for (int i = _snapshots.Count - 1; i >= 0; i--)
                {
                    BlockPlacementEntry s = _snapshots[i];
                    _grid.TryPlaceBlock(s.Definition, s.Origin, s.Rotation, s.Color, out _, s.IsMirrored);
                }

                for (int i = 0; i < _removedCables.Count; i++)
                {
                    _grid.SetCableAt(_removedCables[i].Cell, _removedCables[i].OldTier);
                }
            }
            finally
            {
                _grid.EndBatchUpdate();
            }
        }
    }

    public class SetCablesCommand : IEditorCommand
    {
        private readonly ShipGrid _grid;
        private readonly List<BlockCableEntry> _entries;

        public string Description => _entries.Count > 1
            ? $"Route {_entries.Count} Power Cables"
            : "Route Power Cable";

        public SetCablesCommand(ShipGrid grid, List<BlockCableEntry> entries)
        {
            _grid = grid;
            _entries = new List<BlockCableEntry>(entries);
        }

        public void Execute()
        {
            _grid.BeginBatchUpdate();
            try
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    _grid.SetCableAt(_entries[i].Cell, _entries[i].NewTier);
                }
            }
            finally
            {
                _grid.EndBatchUpdate();
            }
        }

        public void Undo()
        {
            _grid.BeginBatchUpdate();
            try
            {
                for (int i = _entries.Count - 1; i >= 0; i--)
                {
                    _grid.SetCableAt(_entries[i].Cell, _entries[i].OldTier);
                }
            }
            finally
            {
                _grid.EndBatchUpdate();
            }
        }
    }

    public class PaintBlocksCommand : IEditorCommand
    {
        private readonly ShipGrid _grid;
        private readonly List<BlockPaintEntry> _entries;

        public string Description => _entries.Count > 1
            ? $"Paint {_entries.Count} Blocks"
            : "Paint Block";

        public PaintBlocksCommand(ShipGrid grid, List<BlockPaintEntry> entries)
        {
            _grid = grid;
            _entries = new List<BlockPaintEntry>(entries);
        }

        public void Execute()
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_grid.TryGetBlockAt(_entries[i].SampleCell, out PlacedBlockInstance block))
                {
                    _grid.PaintBlock(block, _entries[i].NewColor);
                }
            }
        }

        public void Undo()
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (_grid.TryGetBlockAt(_entries[i].SampleCell, out PlacedBlockInstance block))
                {
                    _grid.PaintBlock(block, _entries[i].OldColor);
                }
            }
        }
    }

    public class EditorCommandHistory
    {
        private readonly int _maxSteps;
        private readonly LinkedList<IEditorCommand> _undoList = new();
        private readonly Stack<IEditorCommand> _redoStack = new();

        public event Action OnHistoryChanged;

        public bool CanUndo => _undoList.Count > 0;
        public bool CanRedo => _redoStack.Count > 0;
        public int UndoCount => _undoList.Count;
        public int RedoCount => _redoStack.Count;

        public EditorCommandHistory(int maxSteps = 100)
        {
            _maxSteps = Mathf.Max(50, maxSteps);
        }

        public void ExecuteCommand(IEditorCommand command)
        {
            if (command == null) return;

            command.Execute();
            _undoList.AddLast(command);
            while (_undoList.Count > _maxSteps)
            {
                _undoList.RemoveFirst();
            }

            _redoStack.Clear();
            OnHistoryChanged?.Invoke();
        }

        public bool Undo()
        {
            if (_undoList.Count == 0) return false;

            IEditorCommand cmd = _undoList.Last.Value;
            _undoList.RemoveLast();
            cmd.Undo();
            _redoStack.Push(cmd);

            OnHistoryChanged?.Invoke();
            return true;
        }

        public bool Redo()
        {
            if (_redoStack.Count == 0) return false;

            IEditorCommand cmd = _redoStack.Pop();
            cmd.Execute();
            _undoList.AddLast(cmd);

            OnHistoryChanged?.Invoke();
            return true;
        }

        public void Clear()
        {
            _undoList.Clear();
            _redoStack.Clear();
            OnHistoryChanged?.Invoke();
        }
    }
}