using System;
using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.Core;

namespace VoxelStarship.EditorMode
{
    public struct ThrusterExhaustIssue
    {
        public PlacedBlockInstance Thruster;
        public Vector3 StartWorld;
        public Vector3 BlockedWorld;
        public int BlockingDistanceCells;
        public float OutputMultiplier; // 0.0 if blocked close, 0.5 if blocked further back
    }

    public class ShipStatsReport
    {
        public int BlockCount;
        public float TotalMass;
        public float RawThrust;
        public float EffectiveThrust;
        public float ThrustToWeight;
        public float EstimatedAcceleration;
        public float EstimatedTurnRateDeg;

        public float PowerGeneration;
        public float PowerConsumption;
        public float SustainedWeaponPowerDraw;
        public float TotalFuelBurnPerSec;
        public float TotalAmmoBurnPerSec;
        public float NetPower => PowerGeneration - PowerConsumption;
        public float NetPeakPower => PowerGeneration - (PowerConsumption + SustainedWeaponPowerDraw);

        public float HeatGeneration;
        public float HeatDissipation;
        public float NetHeat => HeatGeneration - HeatDissipation;

        public float TotalHullHP;
        public float TotalShieldPool;
        public float TotalAmmoPool;
        public float TotalFuelPool;
        public float TotalCargoPool;
        public int ActiveCargoBayCount;
        public ResourceCost TotalCost;
        public float EstimatedBuildTimeSeconds;
        public string EstimatedShipClass = "Corvette";

        public PropulsionProfile Propulsion;
        public int CommandPointsProvided;
        public int CommandPointsUsed;
        public float CommandEfficiency = 1f;
        public PowerNetworkResult PowerNetwork;
        public WeaponLogisticsResult WeaponLogistics;
        public int EmbeddedCableCount;

        public bool HasCockpit;
        public readonly HashSet<PlacedBlockInstance> DisconnectedBlocks = new();
        public readonly List<ThrusterExhaustIssue> BlockedThrusters = new();
        public readonly List<ThrusterExhaustIssue> BlockedCargoBays = new();
        public readonly HashSet<PlacedBlockInstance> EnclosedHeatBlocks = new();
        public readonly HashSet<PlacedBlockInstance> UnpoweredBlocks = new();
        public readonly HashSet<PlacedBlockInstance> UnfedAmmoWeapons = new();
        public readonly HashSet<PlacedBlockInstance> UnfedReactors = new();
        public readonly HashSet<PlacedBlockInstance> UnlinkedCargoHolds = new();
        public readonly HashSet<PlacedBlockInstance> UnfedCargoBays = new();
        public readonly HashSet<PlacedBlockInstance> UnconnectedEnhancers = new();
        public readonly Dictionary<PlacedBlockInstance, int> BlockToIndex = new();

        public readonly List<string> Errors = new();
        public readonly List<string> Warnings = new();

        public bool CanSave => BlockCount > 0 && HasCockpit && DisconnectedBlocks.Count == 0;
    }

    public class ShipValidator : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private ShipGrid shipGrid;

        [Header("Validation Rules")]
        [SerializeField] private int thrusterClearanceCells = 6;
        [SerializeField] private int thrusterSevereBlockDistance = 2;
        [SerializeField] private int cargoBayClearanceCells = 4;
        [SerializeField] private float enclosedHeatPenaltyMultiplier = 0.75f;

        [Header("Highlight Colors")]
        [SerializeField] private Color disconnectedHighlight = new Color(1f, 0.22f, 0.22f, 1f);
        [SerializeField] private Color warningHighlight = new Color(1f, 0.65f, 0.12f, 1f);

        private static readonly Vector3Int[] CardinalDirs =
        {
            Vector3Int.right, Vector3Int.left,
            Vector3Int.up, Vector3Int.down,
            Vector3Int.forward, Vector3Int.back
        };

        public ShipStatsReport LatestReport { get; private set; } = new ShipStatsReport();
        public event Action<ShipStatsReport> OnReportUpdated;

        private void Awake()
        {
            if (shipGrid == null) shipGrid = FindAnyObjectByType<ShipGrid>();
        }

        private void OnEnable()
        {
            if (shipGrid != null) shipGrid.OnGridChanged += Revalidate;
        }

        private void OnDisable()
        {
            if (shipGrid != null) shipGrid.OnGridChanged -= Revalidate;
        }

        private void Start()
        {
            Revalidate();
        }

        public void Revalidate()
        {
            var report = new ShipStatsReport();
            if (shipGrid == null)
            {
                LatestReport = report;
                OnReportUpdated?.Invoke(report);
                return;
            }

            IReadOnlyList<PlacedBlockInstance> blocks = shipGrid.AllBlocks;
            report.BlockCount = blocks.Count;

            if (blocks.Count == 0)
            {
                report.Errors.Add("Ship has no blocks.");
                LatestReport = report;
                OnReportUpdated?.Invoke(report);
                return;
            }

            // 1. Connectivity BFS from Cockpit(s)
            RunConnectivityBFS(blocks, report);

            // 2. Thruster Exhaust Checks & Exterior Cargo Bay Door Clearance Checks
            var blockedThrusterLookup = new Dictionary<PlacedBlockInstance, float>();
            RunThrusterExhaustChecks(blocks, report, blockedThrusterLookup);

            var blockedCargoBaySet = new HashSet<PlacedBlockInstance>();
            RunCargoBayClearanceChecks(blocks, report, blockedCargoBaySet);

            // 3. Enclosed Heat Block Checks
            RunHeatEnclosureChecks(blocks, report);

            // 3A. Reactor Multistructure & Fuel Logistics Pre-Pass (so fueled/upgraded reactor MW feeds into PowerNetworkSolver)
            var reactorPreNodes = new List<LogisticsBlockNode>(blocks.Count);
            for (int i = 0; i < blocks.Count; i++)
            {
                Vector3Int[] feedCells = GridMath.GetFeedPortCells(blocks[i].Data.Position, blocks[i].Definition, blocks[i].Data.Rotation, blocks[i].OccupiedCells);
                reactorPreNodes.Add(new LogisticsBlockNode
                {
                    BlockIndex = i,
                    Definition = blocks[i].Definition,
                    OccupiedCells = feedCells,
                    PowerEfficiency = 1f
                });
            }
            WeaponLogisticsResult reactorPre = WeaponLogisticsSolver.SolveReactorPrePass(reactorPreNodes);
            Dictionary<int, ReactorUpgradeModifiers> reactorUpgrades = reactorPre.ReactorUpgrades;

            // 3B. Power Network Solver (Reactors -> Conduits / Embedded Cables -> Consumers)
            var powerNodes = new List<PowerBlockNode>(blocks.Count);
            Vector3 comWorld = shipGrid.CalculateCenterOfMass();
            float momentOfInertia = 0f;

            for (int i = 0; i < blocks.Count; i++)
            {
                PlacedBlockInstance b = blocks[i];
                BlockDefinitionSO d = b.Definition;
                float heatEfficiency = report.EnclosedHeatBlocks.Contains(b) ? enclosedHeatPenaltyMultiplier : 1f;
                ReactorUpgradeModifiers rMods = reactorUpgrades.TryGetValue(i, out var rm) ? rm : ReactorUpgradeModifiers.Identity;
                bool isUnfedReactor = d.Category == BlockCategory.Reactor && reactorPre.UnfedReactorIndices.Contains(i);
                float effectivePowerGen = isUnfedReactor ? 0f : (d.PowerGeneration + rMods.BonusPowerMW) * heatEfficiency;

                Vector3Int[] feedCells = GridMath.GetFeedPortCells(b.Data.Position, d, b.Data.Rotation, b.OccupiedCells);

                powerNodes.Add(new PowerBlockNode
                {
                    BlockIndex = i,
                    Definition = d,
                    OccupiedCells = feedCells,
                    EffectivePowerGeneration = effectivePowerGen,
                    PowerDemand = d.PowerConsumption
                });

                Vector3 avgPos = Vector3.zero;
                for (int c = 0; c < b.OccupiedCells.Length; c++)
                    avgPos += GridMath.GridToWorld(b.OccupiedCells[c], shipGrid.GridScale);
                avgPos /= b.OccupiedCells.Length;

                momentOfInertia += Mathf.Max(0.01f, d.Mass) * ((avgPos - comWorld).sqrMagnitude + 0.65f);
            }

            report.PowerNetwork = PowerNetworkSolver.Solve(powerNodes, shipGrid.AllCables);
            report.EmbeddedCableCount = shipGrid.AllCables.Count;

            // 3C. Weapon Logistics Solver (Shell/Rocket Depots + Conveyors + Energy Multistructure Hubs)
            var logisticsNodes = new List<LogisticsBlockNode>(blocks.Count);
            for (int i = 0; i < blocks.Count; i++)
            {
                report.BlockToIndex[blocks[i]] = i;
                Vector3Int[] feedCells = GridMath.GetFeedPortCells(blocks[i].Data.Position, blocks[i].Definition, blocks[i].Data.Rotation, blocks[i].OccupiedCells);
                logisticsNodes.Add(new LogisticsBlockNode
                {
                    BlockIndex = i,
                    Definition = blocks[i].Definition,
                    OccupiedCells = feedCells,
                    PowerEfficiency = report.PowerNetwork.GetBlockEfficiency(i)
                });
            }
            report.WeaponLogistics = WeaponLogisticsSolver.Solve(logisticsNodes);

            foreach (int unfedIdx in report.WeaponLogistics.UnfedAmmoWeaponIndices)
            {
                if (unfedIdx >= 0 && unfedIdx < blocks.Count)
                    report.UnfedAmmoWeapons.Add(blocks[unfedIdx]);
            }

            foreach (int unfedReactorIdx in report.WeaponLogistics.UnfedReactorIndices)
            {
                if (unfedReactorIdx >= 0 && unfedReactorIdx < blocks.Count)
                    report.UnfedReactors.Add(blocks[unfedReactorIdx]);
            }

            foreach (int unfedBayIdx in report.WeaponLogistics.UnfedCargoBayIndices)
            {
                if (unfedBayIdx >= 0 && unfedBayIdx < blocks.Count)
                    report.UnfedCargoBays.Add(blocks[unfedBayIdx]);
            }

            // Determine which Cargo Clusters are backed by at least one powered AND unobstructed Exterior Cargo Bay
            var activeCargoClusterIds = new HashSet<int>();
            for (int i = 0; i < blocks.Count; i++)
            {
                PlacedBlockInstance b = blocks[i];
                if (!b.Definition.IsCargoBay) continue;
                bool bayActive = !blockedCargoBaySet.Contains(b) && report.PowerNetwork.GetBlockEfficiency(i) > 0.01f;
                if (bayActive)
                {
                    report.ActiveCargoBayCount++;
                    if (report.WeaponLogistics.CargoBayToAllClusters.TryGetValue(i, out List<AmmoClusterInfo> cargoClusters))
                    {
                        for (int ci = 0; ci < cargoClusters.Count; ci++)
                            activeCargoClusterIds.Add(cargoClusters[ci].ClusterId);
                    }
                    else if (report.WeaponLogistics.CargoBayToCluster.TryGetValue(i, out AmmoClusterInfo cargoCluster))
                    {
                        activeCargoClusterIds.Add(cargoCluster.ClusterId);
                    }
                }
            }

            foreach (int unconIdx in report.WeaponLogistics.UnconnectedEnhancerIndices)
            {
                if (unconIdx >= 0 && unconIdx < blocks.Count)
                    report.UnconnectedEnhancers.Add(blocks[unconIdx]);
            }

            foreach (int unpoweredIdx in report.PowerNetwork.UnpoweredBlockIndices)
            {
                if (unpoweredIdx >= 0 && unpoweredIdx < blocks.Count)
                    report.UnpoweredBlocks.Add(blocks[unpoweredIdx]);
            }

            // Include embedded cable resource costs
            foreach (var kvp in shipGrid.AllCables)
            {
                if (kvp.Value != CableTier.None)
                    report.TotalCost += CableTierInfo.GetCostPerCell(kvp.Value);
            }

            // 4. Aggregate Ship Metrics, Command Points, Gyro Torque, and Directional Thrusters
            var thrusterSamples = new List<ThrusterSample>();
            float totalGyroTorque = 0f;
            Quaternion forwardAlign = Quaternion.Inverse(Quaternion.Euler(0f, shipGrid.ForwardYaw, 0f));

            for (int i = 0; i < blocks.Count; i++)
            {
                PlacedBlockInstance b = blocks[i];
                BlockDefinitionSO d = b.Definition;
                float powerEff = report.PowerNetwork.GetBlockEfficiency(i);

                ReactorUpgradeModifiers rMods = reactorUpgrades.TryGetValue(i, out var rm) ? rm : ReactorUpgradeModifiers.Identity;
                report.TotalMass += d.Mass;
                report.TotalHullHP += d.MaxHealth + rMods.BonusMaxHealth;
                if (d.ShieldCapacity > 0.01f)
                {
                    ShieldUpgradeModifiers sMods = report.WeaponLogistics != null
                        ? report.WeaponLogistics.GetShieldUpgradeModifiers(i)
                        : ShieldUpgradeModifiers.Identity;
                    report.TotalShieldPool += d.ShieldCapacity * powerEff * Mathf.Max(0.5f, sMods.CapacityMultiplier);
                }
                if (d.AmmoCapacity > 0.01f)
                {
                    AmmoKind storageKind = WeaponLogisticsSolver.ResolveDepotOrConveyorKind(d);
                    if (storageKind == AmmoKind.Fuel)
                    {
                        report.TotalFuelPool += d.AmmoCapacity;
                    }
                    else if (storageKind == AmmoKind.Cargo)
                    {
                        bool hasActiveBay = report.WeaponLogistics != null
                                            && report.WeaponLogistics.DepotToAmmoCluster.TryGetValue(i, out AmmoClusterInfo cargoCl)
                                            && activeCargoClusterIds.Contains(cargoCl.ClusterId);
                        if (hasActiveBay)
                            report.TotalCargoPool += d.AmmoCapacity;
                        else
                            report.UnlinkedCargoHolds.Add(b);
                    }
                    else
                    {
                        report.TotalAmmoPool += d.AmmoCapacity;
                    }
                }
                report.TotalCost += d.Cost;
                report.EstimatedBuildTimeSeconds += d.BuildTimeSeconds;

                report.CommandPointsProvided += d.CommandPointGeneration;
                report.CommandPointsUsed += d.CommandPointCost;

                float heatEfficiency = report.EnclosedHeatBlocks.Contains(b) ? enclosedHeatPenaltyMultiplier : 1f;
                bool isUnfedReactor = d.Category == BlockCategory.Reactor && report.UnfedReactors.Contains(b);
                float blockEffectivePowerGen = isUnfedReactor ? 0f : (d.PowerGeneration + rMods.BonusPowerMW) * heatEfficiency;
                report.PowerGeneration += blockEffectivePowerGen;
                report.PowerConsumption += d.PowerConsumption;
                report.HeatGeneration += Mathf.Max(0f, d.HeatGeneration - rMods.HeatReduction);
                report.HeatDissipation += d.HeatDissipation;

                if (d.Category == BlockCategory.Reactor && blockEffectivePowerGen > 0.01f)
                {
                    report.TotalFuelBurnPerSec += 0.025f * blockEffectivePowerGen;
                }

                if (d.WeaponDefinition != null)
                {
                    WeaponDefinitionSO w = d.WeaponDefinition;
                    WeaponUpgradeModifiers wMods = report.WeaponLogistics != null
                        ? report.WeaponLogistics.GetUpgradeModifiers(i)
                        : WeaponUpgradeModifiers.Identity;
                    float effCd = Mathf.Max(0.05f, w.FireCooldownSeconds / Mathf.Max(0.25f, wMods.FireRateMultiplier));
                    int burst = Mathf.Max(1, w.BurstCount);
                    float effShotPwr = w.PowerCostPerShot * wMods.ShotPowerCostMultiplier;
                    if (effShotPwr > 0.01f)
                    {
                        report.SustainedWeaponPowerDraw += (effShotPwr * burst) / effCd;
                    }
                    if (w.AmmoCostPerShot > 0.01f)
                    {
                        report.TotalAmmoBurnPerSec += (w.AmmoCostPerShot * burst) / effCd;
                    }
                }

                if (d.GyroTorque > 0f)
                {
                    totalGyroTorque += d.GyroTorque * powerEff;
                }

                if (d.ThrustForce > 0f)
                {
                    ThrusterUpgradeModifiers tMods = report.WeaponLogistics != null
                        ? report.WeaponLogistics.GetThrusterUpgradeModifiers(i)
                        : ThrusterUpgradeModifiers.Identity;

                    report.RawThrust += d.ThrustForce;
                    float exhaustMult = blockedThrusterLookup.TryGetValue(b, out float m) ? m : 1f;
                    float baseMult = exhaustMult * powerEff;
                    float effectiveForce = d.ThrustForce * baseMult * Mathf.Max(0.5f, tMods.ThrustMultiplier);
                    float effectiveRampUp = Mathf.Max(0.15f, (d.ThrusterRampUpSeconds > 0.01f ? d.ThrusterRampUpSeconds : 0.65f) * Mathf.Clamp(tMods.RampUpMultiplier, 0.25f, 1f));

                    if (tMods.BonusVectorTorque > 0.01f && baseMult > 0.01f)
                    {
                        totalGyroTorque += tMods.BonusVectorTorque * baseMult;
                    }

                    Vector3 avgPos = Vector3.zero;
                    for (int c = 0; c < b.OccupiedCells.Length; c++)
                        avgPos += GridMath.GridToWorld(b.OccupiedCells[c], shipGrid.GridScale);
                    avgPos /= b.OccupiedCells.Length;

                    thrusterSamples.Add(new ThrusterSample
                    {
                        LocalPosRelativeToCom = forwardAlign * (avgPos - comWorld),
                        LocalThrustDir = (forwardAlign * (b.Data.Rotation.ToQuaternion() * Vector3.forward)).normalized,
                        EffectiveThrustKN = effectiveForce,
                        RampUpSeconds = effectiveRampUp
                    });
                }
            }

            report.CommandEfficiency = (report.CommandPointsUsed > report.CommandPointsProvided && report.CommandPointsUsed > 0)
                ? Mathf.Clamp((float)report.CommandPointsProvided / report.CommandPointsUsed, 0.25f, 1f)
                : 1f;

            // Derived Directional Propulsion Metrics
            float safeMass = Mathf.Max(1f, report.TotalMass);
            report.Propulsion = PropulsionCalculator.Calculate(safeMass, momentOfInertia, thrusterSamples, report.CommandEfficiency, totalGyroTorque);
            report.EffectiveThrust = report.Propulsion.TotalEffectiveThrust;
            report.ThrustToWeight = report.Propulsion.ThrustToWeight;
            report.EstimatedAcceleration = report.Propulsion.ForwardAccel;
            report.EstimatedTurnRateDeg = report.Propulsion.TurnRateDegPerSec;
            report.EstimatedShipClass = ClassifyShip(report.BlockCount, report.TotalMass);

            // 5. Build Human-Readable Error & Warning Lists
            if (!report.HasCockpit)
                report.Errors.Add("Missing Cockpit / Command Bridge (required to save).");

            if (report.DisconnectedBlocks.Count > 0)
                report.Errors.Add($"{report.DisconnectedBlocks.Count} disconnected block(s) highlighted in red.");

            if (report.CommandPointsUsed > report.CommandPointsProvided)
                report.Warnings.Add($"Command overload ({report.CommandPointsUsed}/{report.CommandPointsProvided} CP) — {report.CommandEfficiency * 100f:0}% efficiency. Add Command Bridge/Cockpit.");

            if (report.UnpoweredBlocks.Count > 0)
                report.Warnings.Add($"{report.UnpoweredBlocks.Count} system(s) unpowered! Route cables (C) from Fusion Reactor.");

            if (report.UnfedAmmoWeapons.Count > 0)
                report.Warnings.Add($"{report.UnfedAmmoWeapons.Count} gun(s) lack ammo feed! Link to Shell/Rocket Depot via Conveyor.");

            if (report.UnfedReactors.Count > 0)
                report.Warnings.Add($"{report.UnfedReactors.Count} reactor(s) lack fuel feed! Link to Fusion Fuel Tank via Fuel Pipe.");

            if (report.BlockedCargoBays.Count > 0)
                report.Warnings.Add($"{report.BlockedCargoBays.Count} exterior Cargo Bay(s) have obstructed +Z doors! Keep {cargoBayClearanceCells} cells clear in front.");

            if (report.UnlinkedCargoHolds.Count > 0)
                report.Warnings.Add($"{report.UnlinkedCargoHolds.Count} Cargo Hold(s) lack an active Exterior Cargo Bay link (0 usable cargo)! Connect via Cargo Conveyor.");

            if (report.UnfedCargoBays.Count > 0)
                report.Warnings.Add($"{report.UnfedCargoBays.Count} Exterior Cargo Bay(s) have no Cargo Hold connected! Link holds via Cargo Conveyor.");

            if (report.UnconnectedEnhancers.Count > 0)
                report.Warnings.Add($"{report.UnconnectedEnhancers.Count} enhancer/hub block(s) unconnected — link to matching Weapon/Shield/Thruster.");

            if (report.PowerNetwork != null && report.PowerNetwork.OverloadedCells.Count > 0)
                report.Warnings.Add($"{report.PowerNetwork.OverloadedCells.Count} cable(s) overloaded! Upgrade cable tier or add 1x1x1 Power Conduit.");

            if (report.BlockedThrusters.Count > 0)
                report.Warnings.Add($"{report.BlockedThrusters.Count} thruster(s) have obstructed exhaust plumes.");

            if (report.EnclosedHeatBlocks.Count > 0)
                report.Warnings.Add($"{report.EnclosedHeatBlocks.Count} high-heat block(s) enclosed (-25% efficiency).");

            if (report.NetPower < 0f)
                report.Warnings.Add($"Power deficit ({report.NetPower:0.#} MW). Add Reactors.");

            if (report.NetHeat > 0f)
                report.Warnings.Add($"Heat surplus (+{report.NetHeat:0.#}). Add Radiators/Hull vents.");

            if (!report.Propulsion.CanMove)
                report.Warnings.Add("No powered thrust! Ship will be completely immobile.");

            // 6. Apply Non-Destructive Visual Highlights
            for (int i = 0; i < blocks.Count; i++)
            {
                PlacedBlockInstance b = blocks[i];
                if (report.DisconnectedBlocks.Contains(b))
                {
                    b.SetHighlightOverride(disconnectedHighlight);
                }
                else if (blockedThrusterLookup.ContainsKey(b)
                         || blockedCargoBaySet.Contains(b)
                         || report.EnclosedHeatBlocks.Contains(b)
                         || report.UnpoweredBlocks.Contains(b)
                         || report.UnfedAmmoWeapons.Contains(b)
                         || report.UnfedReactors.Contains(b)
                         || report.UnlinkedCargoHolds.Contains(b)
                         || report.UnfedCargoBays.Contains(b)
                         || report.UnconnectedEnhancers.Contains(b))
                {
                    b.SetHighlightOverride(warningHighlight);
                }
                else
                {
                    b.SetHighlightOverride(null);
                }
            }

            LatestReport = report;
            OnReportUpdated?.Invoke(report);
        }

        private void RunConnectivityBFS(IReadOnlyList<PlacedBlockInstance> blocks, ShipStatsReport report)
        {
            var visitedBlocks = new HashSet<PlacedBlockInstance>();
            var queue = new Queue<Vector3Int>();

            // Seed BFS with every Cockpit block
            for (int i = 0; i < blocks.Count; i++)
            {
                if (blocks[i].Definition.Category == BlockCategory.Cockpit)
                {
                    report.HasCockpit = true;
                    if (visitedBlocks.Add(blocks[i]))
                    {
                        foreach (Vector3Int cell in blocks[i].OccupiedCells)
                            queue.Enqueue(cell);
                    }
                }
            }

            if (!report.HasCockpit)
            {
                for (int i = 0; i < blocks.Count; i++)
                    report.DisconnectedBlocks.Add(blocks[i]);
                return;
            }

            while (queue.Count > 0)
            {
                Vector3Int current = queue.Dequeue();
                for (int d = 0; d < CardinalDirs.Length; d++)
                {
                    Vector3Int neighborCell = current + CardinalDirs[d];
                    if (shipGrid.TryGetBlockAt(neighborCell, out PlacedBlockInstance neighbor) &&
                        visitedBlocks.Add(neighbor))
                    {
                        foreach (Vector3Int cell in neighbor.OccupiedCells)
                            queue.Enqueue(cell);
                    }
                }
            }

            for (int i = 0; i < blocks.Count; i++)
            {
                if (!visitedBlocks.Contains(blocks[i]))
                {
                    report.DisconnectedBlocks.Add(blocks[i]);
                }
            }
        }

        private void RunThrusterExhaustChecks(
            IReadOnlyList<PlacedBlockInstance> blocks,
            ShipStatsReport report,
            Dictionary<PlacedBlockInstance, float> multiplierOut)
        {
            for (int i = 0; i < blocks.Count; i++)
            {
                PlacedBlockInstance b = blocks[i];
                if (!b.Definition.RequiresClearBack && b.Definition.Category != BlockCategory.Engine)
                    continue;

                Vector3 exhaustVec = b.Data.Rotation.ToQuaternion() * Vector3.back;
                Vector3Int exhaustDir = new Vector3Int(
                    Mathf.RoundToInt(exhaustVec.x),
                    Mathf.RoundToInt(exhaustVec.y),
                    Mathf.RoundToInt(exhaustVec.z)
                );

                if (exhaustDir == Vector3Int.zero) continue;

                int closestHitDist = int.MaxValue;
                Vector3Int hitOriginCell = b.Data.Position;
                Vector3Int hitTargetCell = b.Data.Position;

                foreach (Vector3Int cell in b.OccupiedCells)
                {
                    // Skip internal cells of the same multi-cell engine that aren't on the back face
                    if (shipGrid.TryGetBlockAt(cell + exhaustDir, out PlacedBlockInstance immediate) && immediate == b)
                        continue;

                    for (int step = 1; step <= thrusterClearanceCells; step++)
                    {
                        Vector3Int probe = cell + exhaustDir * step;
                        if (shipGrid.TryGetBlockAt(probe, out PlacedBlockInstance obstacle) && obstacle != b)
                        {
                            if (step < closestHitDist)
                            {
                                closestHitDist = step;
                                hitOriginCell = cell;
                                hitTargetCell = probe;
                            }
                            break;
                        }
                    }
                }

                if (closestHitDist <= thrusterClearanceCells)
                {
                    float outputMult = closestHitDist <= thrusterSevereBlockDistance ? 0f : 0.5f;
                    multiplierOut[b] = outputMult;

                    report.BlockedThrusters.Add(new ThrusterExhaustIssue
                    {
                        Thruster = b,
                        StartWorld = GridMath.GridToWorld(hitOriginCell, shipGrid.GridScale),
                        BlockedWorld = GridMath.GridToWorld(hitTargetCell, shipGrid.GridScale),
                        BlockingDistanceCells = closestHitDist,
                        OutputMultiplier = outputMult
                    });
                }
            }
        }

        private void RunCargoBayClearanceChecks(
            IReadOnlyList<PlacedBlockInstance> blocks,
            ShipStatsReport report,
            HashSet<PlacedBlockInstance> blockedOut)
        {
            for (int i = 0; i < blocks.Count; i++)
            {
                PlacedBlockInstance b = blocks[i];
                if (!b.Definition.IsCargoBay && !b.Definition.RequiresClearFront)
                    continue;

                Vector3 doorVec = b.Data.Rotation.ToQuaternion() * Vector3.forward;
                Vector3Int doorDir = new Vector3Int(
                    Mathf.RoundToInt(doorVec.x),
                    Mathf.RoundToInt(doorVec.y),
                    Mathf.RoundToInt(doorVec.z)
                );
                if (doorDir == Vector3Int.zero) continue;

                int closestHitDist = int.MaxValue;
                Vector3Int hitOriginCell = b.Data.Position;
                Vector3Int hitTargetCell = b.Data.Position;

                foreach (Vector3Int cell in b.OccupiedCells)
                {
                    if (shipGrid.TryGetBlockAt(cell + doorDir, out PlacedBlockInstance immediate) && immediate == b)
                        continue;

                    for (int step = 1; step <= cargoBayClearanceCells; step++)
                    {
                        Vector3Int probe = cell + doorDir * step;
                        if (shipGrid.TryGetBlockAt(probe, out PlacedBlockInstance obstacle) && obstacle != b)
                        {
                            if (step < closestHitDist)
                            {
                                closestHitDist = step;
                                hitOriginCell = cell;
                                hitTargetCell = probe;
                            }
                            break;
                        }
                    }
                }

                if (closestHitDist <= cargoBayClearanceCells)
                {
                    blockedOut.Add(b);
                    report.BlockedCargoBays.Add(new ThrusterExhaustIssue
                    {
                        Thruster = b,
                        StartWorld = GridMath.GridToWorld(hitOriginCell, shipGrid.GridScale),
                        BlockedWorld = GridMath.GridToWorld(hitTargetCell, shipGrid.GridScale),
                        BlockingDistanceCells = closestHitDist,
                        OutputMultiplier = 0f
                    });
                }
            }
        }

        private void RunHeatEnclosureChecks(IReadOnlyList<PlacedBlockInstance> blocks, ShipStatsReport report)
        {
            for (int i = 0; i < blocks.Count; i++)
            {
                PlacedBlockInstance b = blocks[i];
                if (b.Definition.HeatGeneration <= 0f) continue;

                int exposedFaces = 0;
                int adjacentCoolers = 0;

                foreach (Vector3Int cell in b.OccupiedCells)
                {
                    for (int d = 0; d < CardinalDirs.Length; d++)
                    {
                        Vector3Int neighborCell = cell + CardinalDirs[d];
                        if (!shipGrid.TryGetBlockAt(neighborCell, out PlacedBlockInstance neighbor))
                        {
                            exposedFaces++;
                        }
                        else if (neighbor != b && neighbor.Definition.HeatDissipation > 0f)
                        {
                            adjacentCoolers++;
                        }
                    }
                }

                if (exposedFaces == 0 && adjacentCoolers == 0)
                {
                    report.EnclosedHeatBlocks.Add(b);
                }
            }
        }

        private static string ClassifyShip(int blockCount, float mass)
        {
            if (blockCount <= 12 && mass <= 250f) return "Fighter";
            if (blockCount <= 35 && mass <= 700f) return "Corvette";
            if (blockCount <= 80 && mass <= 1800f) return "Frigate";
            if (blockCount <= 180 && mass <= 4500f) return "Cruiser";
            return "Dreadnought";
        }
    }
}