using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VoxelStarship.Core;

namespace VoxelStarship.Tests
{
    [TestFixture]
    public class PowerAndLogisticsSolverTests
    {
        private readonly List<Object> _created = new();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
                if (o != null) Object.DestroyImmediate(o);
            _created.Clear();
        }

        private BlockDefinitionSO MakeBlock(string id, BlockCategory cat, Vector3Int? dims = null)
        {
            var d = ScriptableObject.CreateInstance<BlockDefinitionSO>();
            d.BlockId = id;
            d.DisplayName = id;
            d.Category = cat;
            d.Dimensions = dims ?? Vector3Int.one;
            _created.Add(d);
            return d;
        }

        private WeaponDefinitionSO MakeWeapon(float range, float cooldown, float dmg, float ammoCost = 0f, WeaponArchetype arch = WeaponArchetype.LaserCannon)
        {
            var w = ScriptableObject.CreateInstance<WeaponDefinitionSO>();
            w.Range = range;
            w.FireCooldownSeconds = cooldown;
            w.BaseDamage = dmg;
            w.AmmoCostPerShot = ammoCost;
            w.Archetype = arch;
            _created.Add(w);
            return w;
        }

        // =========================================================================
        // POWER NETWORK SOLVER
        // =========================================================================

        [Test]
        public void PowerNetwork_RoutesThroughEmbeddedCablesAndDetectsUnpoweredBlocks()
        {
            BlockDefinitionSO reactor = MakeBlock("reactor", BlockCategory.Reactor);
            reactor.PowerGeneration = 100f;
            BlockDefinitionSO hull = MakeBlock("hull", BlockCategory.Hull);
            BlockDefinitionSO consumerConnected = MakeBlock("shield_a", BlockCategory.Shield);
            consumerConnected.PowerConsumption = 20f;
            BlockDefinitionSO consumerIsolated = MakeBlock("shield_b", BlockCategory.Shield);
            consumerIsolated.PowerConsumption = 20f;

            var nodes = new List<PowerBlockNode>
            {
                new PowerBlockNode { BlockIndex = 0, Definition = reactor, OccupiedCells = new[] { new Vector3Int(0, 0, 0) }, EffectivePowerGeneration = 100f },
                new PowerBlockNode { BlockIndex = 1, Definition = hull, OccupiedCells = new[] { new Vector3Int(1, 0, 0) } },
                new PowerBlockNode { BlockIndex = 2, Definition = consumerConnected, OccupiedCells = new[] { new Vector3Int(2, 0, 0) }, PowerDemand = 20f },
                new PowerBlockNode { BlockIndex = 3, Definition = consumerIsolated, OccupiedCells = new[] { new Vector3Int(10, 0, 0) }, PowerDemand = 20f }
            };

            var cables = new Dictionary<Vector3Int, CableTier>
            {
                { new Vector3Int(1, 0, 0), CableTier.Tier1_Copper }
            };

            PowerNetworkResult res = PowerNetworkSolver.Solve(nodes, cables);

            Assert.IsTrue(res.PoweredBlockIndices.Contains(2));
            Assert.AreEqual(1f, res.GetBlockEfficiency(2), 0.001f);
            Assert.IsTrue(res.UnpoweredBlockIndices.Contains(3));
            Assert.AreEqual(0f, res.GetBlockEfficiency(3), 0.001f);
            Assert.AreEqual(0, res.OverloadedCells.Count);
        }

        [Test]
        public void PowerNetwork_DetectsCableOverloadAndResolvesWithHeavyConduit()
        {
            BlockDefinitionSO reactor = MakeBlock("reactor", BlockCategory.Reactor);
            reactor.PowerGeneration = 500f;
            BlockDefinitionSO hull = MakeBlock("hull", BlockCategory.Hull);
            BlockDefinitionSO conduit = MakeBlock("conduit", BlockCategory.PowerConduit);
            conduit.BuiltInPowerTransferCapacity = 600f;
            BlockDefinitionSO heavyConsumer = MakeBlock("big_laser", BlockCategory.Weapon);
            heavyConsumer.PowerConsumption = 120f;

            // T1 Copper cable (30 MW) should overload on 120 MW demand
            var nodesOverloaded = new List<PowerBlockNode>
            {
                new PowerBlockNode { BlockIndex = 0, Definition = reactor, OccupiedCells = new[] { new Vector3Int(0, 0, 0) }, EffectivePowerGeneration = 500f },
                new PowerBlockNode { BlockIndex = 1, Definition = hull, OccupiedCells = new[] { new Vector3Int(1, 0, 0) } },
                new PowerBlockNode { BlockIndex = 2, Definition = heavyConsumer, OccupiedCells = new[] { new Vector3Int(2, 0, 0) }, PowerDemand = 120f }
            };
            var t1Cables = new Dictionary<Vector3Int, CableTier> { { new Vector3Int(1, 0, 0), CableTier.Tier1_Copper } };

            PowerNetworkResult overRes = PowerNetworkSolver.Solve(nodesOverloaded, t1Cables);
            Assert.IsTrue(overRes.OverloadedCells.Contains(new Vector3Int(1, 0, 0)), "T1 30MW cable must overload under 120MW load.");
            Assert.Less(overRes.GetBlockEfficiency(2), 0.5f);

            // Replacing cell (1,0,0) with 600 MW Power Conduit clears the overload
            var nodesConduit = new List<PowerBlockNode>
            {
                new PowerBlockNode { BlockIndex = 0, Definition = reactor, OccupiedCells = new[] { new Vector3Int(0, 0, 0) }, EffectivePowerGeneration = 500f },
                new PowerBlockNode { BlockIndex = 1, Definition = conduit, OccupiedCells = new[] { new Vector3Int(1, 0, 0) } },
                new PowerBlockNode { BlockIndex = 2, Definition = heavyConsumer, OccupiedCells = new[] { new Vector3Int(2, 0, 0) }, PowerDemand = 120f }
            };

            PowerNetworkResult okRes = PowerNetworkSolver.Solve(nodesConduit, null);
            Assert.AreEqual(0, okRes.OverloadedCells.Count);
            Assert.AreEqual(1f, okRes.GetBlockEfficiency(2), 0.001f);
        }

        [Test]
        public void PowerNetwork_SplitsLargeLoadAcrossParallelMultiLineConduits()
        {
            // Large Capital Reactor (2x1x1 cells: (0,0,0) and (0,0,1)) feeding a 3,600 MW consumer (2x1x1 cells: (3,0,0) and (3,0,1))
            // via TWO parallel 2,500 MW Power Conduit lines (line A at z=0: x=1,2; line B at z=1: x=1,2).
            BlockDefinitionSO reactor = MakeBlock("capital_reactor", BlockCategory.Reactor);
            reactor.PowerGeneration = 10000f;

            BlockDefinitionSO conduit = MakeBlock("power_conduit_1x1x1", BlockCategory.PowerConduit);
            conduit.BuiltInPowerTransferCapacity = 2500f;

            BlockDefinitionSO hugeConsumer = MakeBlock("super_consumer", BlockCategory.Weapon);
            hugeConsumer.PowerConsumption = 3600f;

            var nodes = new List<PowerBlockNode>
            {
                new PowerBlockNode
                {
                    BlockIndex = 0,
                    Definition = reactor,
                    OccupiedCells = new[] { new Vector3Int(0, 0, 0), new Vector3Int(0, 0, 1) },
                    EffectivePowerGeneration = 10000f
                },
                // Parallel Conduit Line A (z = 0)
                new PowerBlockNode { BlockIndex = 1, Definition = conduit, OccupiedCells = new[] { new Vector3Int(1, 0, 0) } },
                new PowerBlockNode { BlockIndex = 2, Definition = conduit, OccupiedCells = new[] { new Vector3Int(2, 0, 0) } },
                // Parallel Conduit Line B (z = 1)
                new PowerBlockNode { BlockIndex = 3, Definition = conduit, OccupiedCells = new[] { new Vector3Int(1, 0, 1) } },
                new PowerBlockNode { BlockIndex = 4, Definition = conduit, OccupiedCells = new[] { new Vector3Int(2, 0, 1) } },
                new PowerBlockNode
                {
                    BlockIndex = 5,
                    Definition = hugeConsumer,
                    OccupiedCells = new[] { new Vector3Int(3, 0, 0), new Vector3Int(3, 0, 1) },
                    PowerDemand = 3600f
                }
            };

            PowerNetworkResult res = PowerNetworkSolver.Solve(nodes, null);

            Assert.AreEqual(0, res.OverloadedCells.Count, "3600 MW split across two 2500 MW parallel conduits must NOT overload.");
            Assert.AreEqual(1f, res.GetBlockEfficiency(5), 0.001f, "Consumer must receive 100% power efficiency via parallel conduits.");
            // Both parallel lines must carry load (2500 MW on first line, 1100 MW on second line)
            float flowA = res.CellFlowMW[new Vector3Int(1, 0, 0)];
            float flowB = res.CellFlowMW[new Vector3Int(1, 0, 1)];
            Assert.AreEqual(3600f, flowA + flowB, 0.5f, "Total flow across both parallel lines must equal 3600 MW.");
            Assert.Greater(flowA, 1000f);
            Assert.Greater(flowB, 1000f);
        }

        // =========================================================================
        // AMMO & REACTOR FUEL LOGISTICS + VISUAL LINKS
        // =========================================================================

        [Test]
        public void Logistics_ShellsAndRocketsStayStrictlySegregatedAndEmitLinks()
        {
            BlockDefinitionSO shellDepot = MakeBlock("ammo_depot_1x1x1", BlockCategory.AmmoDepot);
            shellDepot.AmmoType = AmmoKind.Shells;
            shellDepot.AmmoCapacity = 200f;

            BlockDefinitionSO shellConv = MakeBlock("ammo_conveyor_1x1x1", BlockCategory.Utility);
            shellConv.AmmoType = AmmoKind.Shells;
            shellConv.IsAmmoConveyor = true;

            BlockDefinitionSO artillery = MakeBlock("turret_artillery", BlockCategory.Weapon);
            artillery.AmmoType = AmmoKind.Shells;
            artillery.WeaponDefinition = MakeWeapon(150f, 3f, 90f, ammoCost: 4f, WeaponArchetype.HeavyArtillery);

            BlockDefinitionSO missileLauncher = MakeBlock("turret_launcher", BlockCategory.Weapon);
            missileLauncher.AmmoType = AmmoKind.Rockets;
            missileLauncher.WeaponDefinition = MakeWeapon(150f, 4f, 65f, ammoCost: 5f, WeaponArchetype.MissileTorpedo);

            var nodes = new List<LogisticsBlockNode>
            {
                new LogisticsBlockNode { BlockIndex = 0, Definition = shellDepot, OccupiedCells = new[] { new Vector3Int(0, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 1, Definition = shellConv, OccupiedCells = new[] { new Vector3Int(1, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 2, Definition = artillery, OccupiedCells = new[] { new Vector3Int(2, 0, 0) }, PowerEfficiency = 1f },
                // Rocket launcher touching Shell conveyor must NOT be fed!
                new LogisticsBlockNode { BlockIndex = 3, Definition = missileLauncher, OccupiedCells = new[] { new Vector3Int(1, 1, 0) }, PowerEfficiency = 1f }
            };

            WeaponLogisticsResult res = WeaponLogisticsSolver.Solve(nodes);

            Assert.IsTrue(res.WeaponToAmmoCluster.ContainsKey(2), "Artillery should be fed by Shell Depot via Shell Conveyor.");
            Assert.IsFalse(res.UnfedAmmoWeaponIndices.Contains(2));
            Assert.IsTrue(res.UnfedAmmoWeaponIndices.Contains(3), "Missile Launcher must NOT accept Shells.");
            Assert.GreaterOrEqual(res.ActiveLogisticsLinks.Count, 2, "Must record Depot<->Conveyor and Conveyor<->Artillery visual links.");
        }

        [Test]
        public void Logistics_FuelStorageAndPipeFeedReactorAndEmitFuelLinks()
        {
            BlockDefinitionSO fuelTank = MakeBlock("fuel_depot_1x1x1", BlockCategory.AmmoDepot);
            fuelTank.AmmoType = AmmoKind.Fuel;
            fuelTank.AmmoCapacity = 1500f;

            BlockDefinitionSO fuelPipe = MakeBlock("fuel_pipe_1x1x1", BlockCategory.Utility);
            fuelPipe.AmmoType = AmmoKind.Fuel;
            fuelPipe.IsAmmoConveyor = true;

            BlockDefinitionSO reactorFed = MakeBlock("reactor_fed", BlockCategory.Reactor);
            reactorFed.PowerGeneration = 960f;

            BlockDefinitionSO reactorUnfed = MakeBlock("reactor_unfed", BlockCategory.Reactor);
            reactorUnfed.PowerGeneration = 960f;

            var nodes = new List<LogisticsBlockNode>
            {
                new LogisticsBlockNode { BlockIndex = 0, Definition = fuelTank, OccupiedCells = new[] { new Vector3Int(0, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 1, Definition = fuelPipe, OccupiedCells = new[] { new Vector3Int(1, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 2, Definition = reactorFed, OccupiedCells = new[] { new Vector3Int(2, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 3, Definition = reactorUnfed, OccupiedCells = new[] { new Vector3Int(10, 0, 0) }, PowerEfficiency = 1f }
            };

            WeaponLogisticsResult res = WeaponLogisticsSolver.Solve(nodes);

            Assert.IsTrue(res.ReactorToFuelCluster.ContainsKey(2));
            Assert.IsFalse(res.UnfedReactorIndices.Contains(2));
            Assert.IsTrue(res.UnfedReactorIndices.Contains(3), "Isolated reactor with no Fuel Tank/Pipe must be marked unfed.");

            int fuelLinkCount = 0;
            foreach (LogisticsLink link in res.ActiveLogisticsLinks)
                if (link.Kind == AmmoKind.Fuel) fuelLinkCount++;
            Assert.GreaterOrEqual(fuelLinkCount, 2, "Fuel links between Tank<->Pipe<->Reactor must be emitted for visualization.");
        }

        // =========================================================================
        // FLAT-GAIN CAPS & LINEAR 1/N UPGRADE EFFICIENCY SHARING
        // =========================================================================

        [Test]
        public void WeaponUpgrades_LinearOneOverNSharing_ThreeGunsGet33PercentEach()
        {
            BlockDefinitionSO hub = MakeBlock("energy_hub", BlockCategory.Utility);
            hub.IsMultistructureHub = true;
            hub.UpgradeTarget = BlockUpgradeTarget.Weapon;

            BlockDefinitionSO rangeUp = MakeBlock("upgrade_range", BlockCategory.Utility);
            rangeUp.UpgradeTarget = BlockUpgradeTarget.Weapon;
            rangeUp.UpgradeStat = WeaponUpgradeStat.Range;
            rangeUp.UpgradeBonusValue = 0.30f; // +30% range
            rangeUp.UpgradeMaxFlatGain = 100f; // High enough cap to test pure 1/N scaling cleanly

            BlockDefinitionSO laser = MakeBlock("laser_gun", BlockCategory.Weapon);
            laser.WeaponDefinition = MakeWeapon(range: 100f, cooldown: 1f, dmg: 20f, ammoCost: 0f);

            // 1 Gun on Hub + 1 Upgrade -> full +30% (+0.30)
            var oneGunNodes = new List<LogisticsBlockNode>
            {
                new LogisticsBlockNode { BlockIndex = 0, Definition = hub, OccupiedCells = new[] { new Vector3Int(0, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 1, Definition = rangeUp, OccupiedCells = new[] { new Vector3Int(0, -1, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 2, Definition = laser, OccupiedCells = new[] { new Vector3Int(1, 0, 0) }, PowerEfficiency = 1f }
            };
            WeaponLogisticsResult r1 = WeaponLogisticsSolver.Solve(oneGunNodes);
            Assert.AreEqual(1.30f, r1.GetUpgradeModifiers(2).RangeMultiplier, 0.001f);

            // 3 Guns sharing same Hub + 1 Upgrade -> 33.33% efficiency per gun -> +10% (+0.10) each!
            var threeGunNodes = new List<LogisticsBlockNode>(oneGunNodes)
            {
                new LogisticsBlockNode { BlockIndex = 3, Definition = laser, OccupiedCells = new[] { new Vector3Int(-1, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 4, Definition = laser, OccupiedCells = new[] { new Vector3Int(0, 0, 1) }, PowerEfficiency = 1f }
            };
            WeaponLogisticsResult r3 = WeaponLogisticsSolver.Solve(threeGunNodes);
            Assert.AreEqual(1.10f, r3.GetUpgradeModifiers(2).RangeMultiplier, 0.002f, "3 guns sharing +30% upgrade must get +10% (33.3% efficiency) each.");
            Assert.AreEqual(1.10f, r3.GetUpgradeModifiers(3).RangeMultiplier, 0.002f);
            Assert.AreEqual(1.10f, r3.GetUpgradeModifiers(4).RangeMultiplier, 0.002f);
        }

        [Test]
        public void ReactorUpgrades_EnforceFlatGainCapOnMassiveReactors()
        {
            BlockDefinitionSO hub = MakeBlock("reactor_hub", BlockCategory.Utility);
            hub.IsMultistructureHub = true;
            hub.UpgradeTarget = BlockUpgradeTarget.Reactor;

            BlockDefinitionSO overcharger = MakeBlock("upgrade_reactor_output", BlockCategory.Utility);
            overcharger.UpgradeTarget = BlockUpgradeTarget.Reactor;
            overcharger.ReactorUpgradeStat = ReactorUpgradeStat.PowerOutput;
            overcharger.UpgradeBonusValue = 0.25f;  // +25%
            overcharger.UpgradeMaxFlatGain = 55f;   // max +55 MW per module

            // Small 80 MW reactor: 25% of 80 = +20 MW (under 55 MW cap)
            BlockDefinitionSO smallReactor = MakeBlock("r_small", BlockCategory.Reactor);
            smallReactor.PowerGeneration = 80f;
            var smallNodes = new List<LogisticsBlockNode>
            {
                new LogisticsBlockNode { BlockIndex = 0, Definition = hub, OccupiedCells = new[] { new Vector3Int(0, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 1, Definition = overcharger, OccupiedCells = new[] { new Vector3Int(1, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 2, Definition = smallReactor, OccupiedCells = new[] { new Vector3Int(-1, 0, 0) }, PowerEfficiency = 1f }
            };
            WeaponLogisticsResult resSmall = WeaponLogisticsSolver.Solve(smallNodes);
            Assert.AreEqual(20f, resSmall.GetReactorUpgradeModifiers(2).BonusPowerMW, 0.01f);

            // Huge 4,320 MW reactor: 25% would be +1,080 MW, MUST be capped at +55 MW!
            BlockDefinitionSO bigReactor = MakeBlock("r_big", BlockCategory.Reactor);
            bigReactor.PowerGeneration = 4320f;
            var bigNodes = new List<LogisticsBlockNode>
            {
                new LogisticsBlockNode { BlockIndex = 0, Definition = hub, OccupiedCells = new[] { new Vector3Int(0, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 1, Definition = overcharger, OccupiedCells = new[] { new Vector3Int(1, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 2, Definition = bigReactor, OccupiedCells = new[] { new Vector3Int(-1, 0, 0) }, PowerEfficiency = 1f }
            };
            WeaponLogisticsResult resBig = WeaponLogisticsSolver.Solve(bigNodes);
            Assert.AreEqual(55f, resBig.GetReactorUpgradeModifiers(2).BonusPowerMW, 0.01f, "Single 1x1x1 upgrade must cap at +55 MW on 3x3x3 reactor.");
        }

        [Test]
        public void ShieldAndThrusterUpgrades_EnforceFlatCapsAndNeverTreatUpgradesAsGenerators()
        {
            BlockDefinitionSO shieldHub = MakeBlock("shield_hub", BlockCategory.Utility);
            shieldHub.IsMultistructureHub = true;
            shieldHub.UpgradeTarget = BlockUpgradeTarget.Shield;

            BlockDefinitionSO capUp = MakeBlock("upgrade_shield_cap", BlockCategory.Utility);
            capUp.UpgradeTarget = BlockUpgradeTarget.Shield;
            capUp.ShieldUpgradeStat = ShieldUpgradeStat.Capacity;
            capUp.UpgradeBonusValue = 0.35f;
            capUp.UpgradeMaxFlatGain = 220f;

            BlockDefinitionSO dreadShield = MakeBlock("shield_dread", BlockCategory.Shield);
            dreadShield.ShieldCapacity = 4200f;

            var sNodes = new List<LogisticsBlockNode>
            {
                new LogisticsBlockNode { BlockIndex = 0, Definition = shieldHub, OccupiedCells = new[] { new Vector3Int(0, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 1, Definition = capUp, OccupiedCells = new[] { new Vector3Int(1, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 2, Definition = dreadShield, OccupiedCells = new[] { new Vector3Int(-1, 0, 0) }, PowerEfficiency = 1f }
            };
            WeaponLogisticsResult sRes = WeaponLogisticsSolver.Solve(sNodes);
            // Effective flat gain = 4200 * (CapacityMultiplier - 1) must be capped at 220!
            float shieldFlatGain = dreadShield.ShieldCapacity * (sRes.GetShieldUpgradeModifiers(2).CapacityMultiplier - 1f);
            Assert.AreEqual(220f, shieldFlatGain, 0.5f, "Shield Capacitor must cap at +220 shield on Dreadnought Shield.");
            Assert.AreEqual(1, sRes.GetEnhancerHostCount(1), "Only the real shield generator should count as a host (not the upgrade itself).");

            // Thruster flat cap test on Capital Engine (6200 kN)
            BlockDefinitionSO thrustHub = MakeBlock("thruster_hub", BlockCategory.Utility);
            thrustHub.IsMultistructureHub = true;
            thrustHub.UpgradeTarget = BlockUpgradeTarget.Engine;

            BlockDefinitionSO boostUp = MakeBlock("upgrade_thrust_boost", BlockCategory.Utility);
            boostUp.UpgradeTarget = BlockUpgradeTarget.Engine;
            boostUp.ThrusterUpgradeStat = ThrusterUpgradeStat.ThrustBoost;
            boostUp.UpgradeBonusValue = 0.25f;
            boostUp.UpgradeMaxFlatGain = 140f;

            BlockDefinitionSO capEngine = MakeBlock("engine_cap", BlockCategory.Engine);
            capEngine.ThrustForce = 6200f;

            var tNodes = new List<LogisticsBlockNode>
            {
                new LogisticsBlockNode { BlockIndex = 0, Definition = thrustHub, OccupiedCells = new[] { new Vector3Int(0, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 1, Definition = boostUp, OccupiedCells = new[] { new Vector3Int(1, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 2, Definition = capEngine, OccupiedCells = new[] { new Vector3Int(-1, 0, 0) }, PowerEfficiency = 1f }
            };
            WeaponLogisticsResult tRes = WeaponLogisticsSolver.Solve(tNodes);
            float thrustFlatGain = capEngine.ThrustForce * (tRes.GetThrusterUpgradeModifiers(2).ThrustMultiplier - 1f);
            Assert.AreEqual(140f, thrustFlatGain, 0.5f, "Thruster Afterburner must cap at +140 kN on Capital Engine.");
        }

        [Test]
        public void CargoNetwork_LinksHoldViaConveyorToExteriorBay_AndFlagsUnlinkedHolds()
        {
            BlockDefinitionSO hold = MakeBlock("cargo_hold_2x2x2", BlockCategory.Utility);
            hold.AmmoType = AmmoKind.Cargo;
            hold.AmmoCapacity = 2400f;

            BlockDefinitionSO conveyor = MakeBlock("cargo_conveyor_1x1x1", BlockCategory.Utility);
            conveyor.AmmoType = AmmoKind.Cargo;
            conveyor.IsAmmoConveyor = true;

            BlockDefinitionSO bay = MakeBlock("cargo_bay_exterior_2x2x2", BlockCategory.Utility);
            bay.AmmoType = AmmoKind.Cargo;
            bay.IsCargoBay = true;

            // 1. Hold (0) <-> Conveyor (1) <-> Exterior Cargo Bay (2) + isolated Unlinked Hold (3)
            var nodes = new List<LogisticsBlockNode>
            {
                new LogisticsBlockNode { BlockIndex = 0, Definition = hold, OccupiedCells = new[] { new Vector3Int(0, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 1, Definition = conveyor, OccupiedCells = new[] { new Vector3Int(1, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 2, Definition = bay, OccupiedCells = new[] { new Vector3Int(2, 0, 0) }, PowerEfficiency = 1f },
                new LogisticsBlockNode { BlockIndex = 3, Definition = hold, OccupiedCells = new[] { new Vector3Int(10, 0, 0) }, PowerEfficiency = 1f }
            };

            WeaponLogisticsResult res = WeaponLogisticsSolver.Solve(nodes);
            Assert.IsTrue(res.CargoBayToCluster.ContainsKey(2), "Exterior Cargo Bay must link to Cargo Hold cluster.");
            Assert.AreEqual(2400f, res.CargoBayToCluster[2].TotalCapacity, 0.01f);
            Assert.IsTrue(res.LinkedCargoHoldIndices.Contains(0), "Connected Cargo Hold must be in LinkedCargoHoldIndices.");
            Assert.IsTrue(res.UnlinkedCargoHoldIndices.Contains(3), "Isolated Cargo Hold must be flagged as Unlinked.");
            Assert.IsFalse(res.UnfedCargoBayIndices.Contains(2));
            Assert.IsTrue(res.ActiveLogisticsLinks.Exists(l => l.Kind == AmmoKind.Cargo), "Cargo network must emit visual Cargo LogisticsLink beams.");
        }
    }
}
