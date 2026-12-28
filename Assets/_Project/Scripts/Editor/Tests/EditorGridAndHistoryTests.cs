using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VoxelStarship.Core;
using VoxelStarship.EditorMode;

namespace VoxelStarship.Tests
{
    [TestFixture]
    public class EditorGridAndHistoryTests
    {
        private const string CatalogPath = "Assets/_Project/Data/Catalog/BlockCatalog.asset";
        private BlockCatalogSO _catalog;
        private GameObject _root;
        private ShipGrid _grid;
        private ShipValidator _validator;

        [SetUp]
        public void SetUp()
        {
            _catalog = AssetDatabase.LoadAssetAtPath<BlockCatalogSO>(CatalogPath);
            Assert.IsNotNull(_catalog, "BlockCatalog.asset is required.");
            _catalog.InitializeLookup();

            _root = new GameObject("TestEditorRig");
            _grid = _root.AddComponent<ShipGrid>();
            _validator = _root.AddComponent<ShipValidator>();

            var gridSo = new SerializedObject(_grid);
            gridSo.FindProperty("blockCatalog").objectReferenceValue = _catalog;
            gridSo.ApplyModifiedPropertiesWithoutUndo();

            var valSo = new SerializedObject(_validator);
            valSo.FindProperty("shipGrid").objectReferenceValue = _grid;
            valSo.ApplyModifiedPropertiesWithoutUndo();
        }

        [TearDown]
        public void TearDown()
        {
            if (_grid != null) _grid.ClearGrid();
            if (_root != null) Object.DestroyImmediate(_root);
        }

        [Test]
        public void ShipGrid_PlaceCollisionBoundsAndMultiCellRemoval()
        {
            BlockDefinitionSO armor2x2x2 = _catalog.GetBlockOrNull("hull_cube_2x2x2");
            BlockDefinitionSO armor1x1x1 = _catalog.GetBlockOrNull("hull_cube_1x1x1");
            Assert.IsNotNull(armor2x2x2);
            Assert.IsNotNull(armor1x1x1);

            Assert.IsTrue(_grid.TryPlaceBlock(armor2x2x2, Vector3Int.zero, Int3.Zero, Color.gray, out PlacedBlockInstance placed));
            Assert.AreEqual(1, _grid.BlockCount);
            Assert.IsTrue(_grid.IsOccupied(new Vector3Int(1, 1, 1)));

            // Overlapping cell must fail
            Assert.IsFalse(_grid.CanPlace(armor1x1x1, new Vector3Int(1, 0, 1), Int3.Zero));
            Assert.IsFalse(_grid.TryPlaceBlock(armor1x1x1, new Vector3Int(1, 0, 1), Int3.Zero, Color.red, out _));

            // Out-of-bounds cell must fail
            Assert.IsFalse(_grid.CanPlace(armor1x1x1, new Vector3Int(999, 0, 0), Int3.Zero));

            // Removing frees all 8 occupied cells
            Assert.IsTrue(_grid.RemoveBlock(placed));
            Assert.AreEqual(0, _grid.BlockCount);
            Assert.IsFalse(_grid.IsOccupied(new Vector3Int(1, 1, 1)));
            Assert.IsTrue(_grid.CanPlace(armor1x1x1, new Vector3Int(1, 0, 1), Int3.Zero));
        }

        [Test]
        public void ShipGrid_AllowsSlopeAndNonSlopeCoOccupancyInSameCell()
        {
            BlockDefinitionSO slope = _catalog.GetBlockOrNull("slope_1x1x1");
            BlockDefinitionSO hull = _catalog.GetBlockOrNull("hull_cube_1x1x1");
            Assert.IsNotNull(slope);
            Assert.IsNotNull(hull);

            Assert.IsTrue(_grid.TryPlaceBlock(slope, Vector3Int.zero, Int3.Zero, Color.gray, out _));
            Assert.IsFalse(_grid.CanPlace(slope, Vector3Int.zero, Int3.Zero), "Two slopes must not occupy the same cell.");
            Assert.IsTrue(_grid.CanPlace(hull, Vector3Int.zero, Int3.Zero), "One non-slope block may share a cell with a non-massive slope.");
        }

        [Test]
        public void ShipGrid_ExportAndLoadBlueprint_PreservesBlocksCablesAndForwardYaw()
        {
            BlockDefinitionSO cockpit = _catalog.GetBlockOrNull("cockpit_core_1x1x1");
            BlockDefinitionSO hull = _catalog.GetBlockOrNull("hull_cube_2x1x1");

            _grid.SetForwardYaw(180);
            Assert.IsTrue(_grid.TryPlaceBlock(cockpit, Vector3Int.zero, Int3.Zero, Color.cyan, out _));
            Assert.IsTrue(_grid.TryPlaceBlock(hull, new Vector3Int(0, -1, 0), new Int3(0, 90, 0), Color.red, out _));
            Assert.IsTrue(_grid.SetCableAt(new Vector3Int(0, -1, 0), CableTier.Tier2_Superconductor));

            ShipBlueprint bp = _grid.ExportBlueprint("RoundTripShip", "QA", "Corvette");
            Assert.AreEqual(2, bp.Blocks.Count);
            Assert.AreEqual(1, bp.PowerCables.Count);
            Assert.AreEqual(180, bp.ForwardYaw);

            _grid.ClearGrid();
            Assert.AreEqual(0, _grid.BlockCount);

            _grid.LoadBlueprint(bp);
            Assert.AreEqual(2, _grid.BlockCount);
            Assert.AreEqual(180, _grid.ForwardYaw);
            Assert.IsTrue(_grid.TryGetCableAt(new Vector3Int(0, -1, 0), out CableTier loadedTier));
            Assert.AreEqual(CableTier.Tier2_Superconductor, loadedTier);
        }

        [Test]
        public void EditorCommandHistory_PlacePaintCableDelete_UndoAndRedo()
        {
            var history = new EditorCommandHistory(50);
            BlockDefinitionSO hull = _catalog.GetBlockOrNull("hull_cube_1x1x1");

            // 1. Place
            history.ExecuteCommand(new PlaceBlocksCommand(_grid, new List<BlockPlacementEntry>
            {
                new BlockPlacementEntry { Definition = hull, Origin = Vector3Int.zero, Rotation = Int3.Zero, Color = Color.gray }
            }));
            Assert.AreEqual(1, _grid.BlockCount);
            Assert.IsTrue(history.CanUndo);

            // 2. Cable
            history.ExecuteCommand(new SetCablesCommand(_grid, new List<BlockCableEntry>
            {
                new BlockCableEntry { Cell = Vector3Int.zero, OldTier = CableTier.None, NewTier = CableTier.Tier3_PlasmaConduit }
            }));
            Assert.IsTrue(_grid.TryGetCableAt(Vector3Int.zero, out CableTier t));
            Assert.AreEqual(CableTier.Tier3_PlasmaConduit, t);

            // 3. Paint
            history.ExecuteCommand(new PaintBlocksCommand(_grid, new List<BlockPaintEntry>
            {
                new BlockPaintEntry { SampleCell = Vector3Int.zero, OldColor = Color.gray, NewColor = Color.blue }
            }));
            Assert.IsTrue(_grid.TryGetBlockAt(Vector3Int.zero, out PlacedBlockInstance placed));
            Assert.AreEqual(PlacedBlockData.ToHex(Color.blue), placed.Data.ColorHex);

            // 4. Delete (and verify Undo restores BOTH block AND embedded cable!)
            history.ExecuteCommand(new DeleteBlocksCommand(_grid, new List<PlacedBlockInstance> { placed }));
            Assert.AreEqual(0, _grid.BlockCount);

            Assert.IsTrue(history.Undo());
            Assert.AreEqual(1, _grid.BlockCount);
            Assert.IsTrue(_grid.TryGetCableAt(Vector3Int.zero, out CableTier restoredTier));
            Assert.AreEqual(CableTier.Tier3_PlasmaConduit, restoredTier, "Undoing DeleteBlocksCommand must restore embedded cables.");

            // Redo delete, then undo all the way back
            Assert.IsTrue(history.Redo());
            Assert.AreEqual(0, _grid.BlockCount);
            Assert.IsTrue(history.Undo()); // restore block
            Assert.IsTrue(history.Undo()); // revert paint
            Assert.IsTrue(history.Undo()); // revert cable
            Assert.IsTrue(history.Undo()); // revert place
            Assert.AreEqual(0, _grid.BlockCount);
            Assert.IsFalse(history.CanUndo);
        }

        [Test]
        public void ShipValidator_ValidatesConnectivityFuelLogisticsAndUpgradedReactorPower()
        {
            BlockDefinitionSO cockpit = _catalog.GetBlockOrNull("cockpit_core_1x1x1");
            BlockDefinitionSO reactor = _catalog.GetBlockOrNull("reactor_fusion_1x1x1");
            BlockDefinitionSO fuelTank = _catalog.GetBlockOrNull("fuel_depot_1x1x1");
            BlockDefinitionSO fuelPipe = _catalog.GetBlockOrNull("fuel_pipe_1x1x1");
            BlockDefinitionSO reactorHub = _catalog.GetBlockOrNull("reactor_hub_1x1x1");
            BlockDefinitionSO outputUp = _catalog.GetBlockOrNull("upgrade_reactor_output_1x1x1");
            BlockDefinitionSO hull = _catalog.GetBlockOrNull("hull_cube_1x1x1");

            // 1. Missing cockpit -> cannot save
            _grid.TryPlaceBlock(hull, Vector3Int.zero, Int3.Zero, Color.gray, out _);
            _validator.Revalidate();
            Assert.IsFalse(_validator.LatestReport.CanSave, "Ship without Cockpit must not be saveable.");

            // 2. Add cockpit + unfed reactor -> reactor produces 0 MW & triggers UnfedReactors
            _grid.TryPlaceBlock(cockpit, new Vector3Int(0, 0, 1), Int3.Zero, Color.gray, out _);
            _grid.TryPlaceBlock(reactor, new Vector3Int(0, 0, -1), Int3.Zero, Color.gray, out _);
            _validator.Revalidate();
            Assert.IsTrue(_validator.LatestReport.CanSave);
            Assert.AreEqual(1, _validator.LatestReport.UnfedReactors.Count, "Reactor without Fuel Tank must be flagged unfed.");
            float unfedPower = _validator.LatestReport.PowerGeneration;

            // 3. Connect Fuel Tank via Fuel Pipe -> reactor comes online!
            _grid.TryPlaceBlock(fuelPipe, new Vector3Int(1, 0, -1), Int3.Zero, Color.gray, out _);
            _grid.TryPlaceBlock(fuelTank, new Vector3Int(2, 0, -1), Int3.Zero, Color.gray, out _);
            _validator.Revalidate();
            Assert.AreEqual(0, _validator.LatestReport.UnfedReactors.Count);
            Assert.Greater(_validator.LatestReport.PowerGeneration, unfedPower + 50f);
            Assert.AreEqual(fuelTank.AmmoCapacity, _validator.LatestReport.TotalFuelPool, 0.01f);
            float baseFueledPower = _validator.LatestReport.PowerGeneration;

            // 4. Attach Reactor Hub + Output Overcharger -> boosts reactor output (+25% of 80 = +20 MW)
            _grid.TryPlaceBlock(reactorHub, new Vector3Int(-1, 0, -1), Int3.Zero, Color.gray, out _);
            _grid.TryPlaceBlock(outputUp, new Vector3Int(-2, 0, -1), Int3.Zero, Color.gray, out _);
            _validator.Revalidate();
            Assert.Greater(_validator.LatestReport.PowerGeneration, baseFueledPower + 10f);

            // 5. Floating disconnected block -> CanSave becomes false
            _grid.TryPlaceBlock(hull, new Vector3Int(15, 0, 0), Int3.Zero, Color.gray, out _);
            _validator.Revalidate();
            Assert.IsFalse(_validator.LatestReport.CanSave);
            Assert.AreEqual(1, _validator.LatestReport.DisconnectedBlocks.Count);
        }

        [Test]
        public void SaveCurrentBlueprint_NewNameCreatesSeparateBlueprintInsteadOfOverwriting()
        {
            string testSubFolder = $"Blueprints_Test_{System.Guid.NewGuid():N}";
            var ctrl = _root.AddComponent<ShipEditorController>();
            var ctrlSo = new SerializedObject(ctrl);
            ctrlSo.FindProperty("shipGrid").objectReferenceValue = _grid;
            ctrlSo.FindProperty("shipValidator").objectReferenceValue = _validator;
            ctrlSo.ApplyModifiedPropertiesWithoutUndo();

            var repoProp = typeof(ShipEditorController).GetProperty("Repository");
            var tempRepo = new LocalBlueprintRepository(testSubFolder);
            repoProp.SetValue(ctrl, tempRepo);

            var prevCtx = System.Threading.SynchronizationContext.Current;
            try
            {
                System.Threading.SynchronizationContext.SetSynchronizationContext(null);
                BlockDefinitionSO cockpit = _catalog.GetBlockOrNull("cockpit_core_1x1x1");
                _grid.TryPlaceBlock(cockpit, Vector3Int.zero, Int3.Zero, Color.gray, out _);
                _validator.Revalidate();

                // Save first ship
                var r1 = ctrl.SaveCurrentBlueprintAsync("Corvette_Alpha").GetAwaiter().GetResult();
                Assert.IsTrue(r1.success, r1.message);
                string id1 = ctrl.CurrentLoadedBlueprintId;

                // Change name and save second ship WITHOUT pressing Reset -> must create a second blueprint!
                var r2 = ctrl.SaveCurrentBlueprintAsync("Corvette_Beta").GetAwaiter().GetResult();
                Assert.IsTrue(r2.success, r2.message);
                string id2 = ctrl.CurrentLoadedBlueprintId;

                Assert.AreNotEqual(id1, id2, "Saving under a new name must generate a new BlueprintId rather than overwriting the first ship.");

                // Saving again under the SAME name updates Corvette_Beta in place
                var r3 = ctrl.SaveCurrentBlueprintAsync("Corvette_Beta").GetAwaiter().GetResult();
                Assert.IsTrue(r3.success, r3.message);
                Assert.AreEqual(id2, ctrl.CurrentLoadedBlueprintId);

                List<ShipBlueprint> stored = tempRepo.GetPlayerBlueprintsAsync().GetAwaiter().GetResult();
                Assert.AreEqual(2, stored.Count, "Both Corvette_Alpha and Corvette_Beta must exist on disk.");
            }
            finally
            {
                System.Threading.SynchronizationContext.SetSynchronizationContext(prevCtx);
                if (System.IO.Directory.Exists(tempRepo.BlueprintsDirectory))
                    System.IO.Directory.Delete(tempRepo.BlueprintsDirectory, recursive: true);
            }
        }

        [Test]
        public void LargeBlueprintLoad_BatchesGridChangedToSingleNotification_AndProgressiveLoaderMatchesSync()
        {
            const int countX = 20, countY = 5, countZ = 10; // 1,000 blocks
            var bp = new ShipBlueprint { ShipName = "Dreadnought_1000", GridScale = 1f };
            for (int x = 0; x < countX; x++)
            {
                for (int y = 0; y < countY; y++)
                {
                    for (int z = 0; z < countZ; z++)
                    {
                        string id = (x == 0 && y == 0 && z == 0) ? "cockpit_core_1x1x1" : "hull_cube_1x1x1";
                        bp.Blocks.Add(new PlacedBlockData(id, new Vector3Int(x, y, z), Vector3Int.zero, new Color(0.35f, 0.42f, 0.50f)));
                    }
                }
            }
            bp.PowerCables.Add(new PowerCableCellData(new Vector3Int(0, 0, 0), CableTier.Tier1_Copper));
            bp.PowerCables.Add(new PowerCableCellData(new Vector3Int(1, 0, 0), CableTier.Tier2_Superconductor));

            int gridChangedCalls = 0;
            _grid.OnGridChanged += () => gridChangedCalls++;

            // 1. Synchronous LoadBlueprint must fire OnGridChanged EXACTLY ONCE for all 1,000 blocks!
            _grid.LoadBlueprint(bp);
            Assert.AreEqual(1000, _grid.BlockCount);
            Assert.AreEqual(2, _grid.AllCables.Count);
            Assert.AreEqual(1, gridChangedCalls, "LoadBlueprint must batch all 1,000 placements into a single OnGridChanged notification.");

            // 2. Progressive coroutine loader must also fire OnGridChanged once and report progress up to 1.0
            gridChangedCalls = 0;
            float lastProgress = -1f;
            bool completed = false;
            var enumerator = _grid.LoadBlueprintProgressive(
                bp,
                onProgress: (p, done, total) =>
                {
                    Assert.GreaterOrEqual(p, lastProgress);
                    lastProgress = p;
                },
                onCompleted: () => completed = true,
                frameBudgetMs: 1.5f);

            int steps = 0;
            while (enumerator.MoveNext() && steps++ < 500) { }

            Assert.IsTrue(completed, "Progressive load must invoke onCompleted.");
            Assert.AreEqual(1f, lastProgress, 0.001f);
            Assert.AreEqual(1000, _grid.BlockCount);
            Assert.AreEqual(2, _grid.AllCables.Count);
            Assert.AreEqual(1, gridChangedCalls, "LoadBlueprintProgressive must fire OnGridChanged once on completion.");

            // 3. Batch DeleteBlocksCommand of 250 blocks must fire OnGridChanged ONCE (and Undo restores all 250 in 1 call)
            var toDelete = new List<PlacedBlockInstance>(250);
            for (int i = 0; i < 250; i++) toDelete.Add(_grid.AllBlocks[i]);

            gridChangedCalls = 0;
            var delCmd = new DeleteBlocksCommand(_grid, toDelete);
            delCmd.Execute();
            Assert.AreEqual(750, _grid.BlockCount);
            Assert.AreEqual(1, gridChangedCalls, "Batch DeleteBlocksCommand must fire OnGridChanged once.");

            gridChangedCalls = 0;
            delCmd.Undo();
            Assert.AreEqual(1000, _grid.BlockCount);
            Assert.AreEqual(1, gridChangedCalls, "Undo of batch DeleteBlocksCommand must fire OnGridChanged once.");
        }
    }
}
