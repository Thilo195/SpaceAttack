using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

namespace VoxelStarship.Core
{
    [Serializable]
    public class ShipBlueprint
    {
        [JsonProperty("blueprintId")]
        public string BlueprintId = Guid.NewGuid().ToString();

        [JsonProperty("shipName")]
        public string ShipName = "Unnamed_Vessel";

        [JsonProperty("authorName")]
        public string AuthorName = "Player1";

        [JsonProperty("shipClass")]
        public string ShipClass = "Corvette";

        [JsonProperty("gridScale")]
        public float GridScale = 1.0f;

        [JsonProperty("forwardYaw")]
        public int ForwardYaw = 0;

        [JsonProperty("blocks")]
        public List<PlacedBlockData> Blocks = new List<PlacedBlockData>();

        [JsonProperty("cables")]
        public List<PowerCableCellData> PowerCables = new List<PowerCableCellData>();

        public ShipBlueprint Clone(bool generateNewId = false)
        {
            var copy = new ShipBlueprint
            {
                BlueprintId = generateNewId ? Guid.NewGuid().ToString() : BlueprintId,
                ShipName = ShipName,
                AuthorName = AuthorName,
                ShipClass = ShipClass,
                GridScale = GridScale,
                ForwardYaw = ForwardYaw,
                Blocks = new List<PlacedBlockData>(Blocks.Count),
                PowerCables = new List<PowerCableCellData>(PowerCables != null ? PowerCables.Count : 0)
            };

            foreach (PlacedBlockData block in Blocks)
            {
                copy.Blocks.Add(block.Clone());
            }

            if (PowerCables != null)
            {
                foreach (PowerCableCellData cable in PowerCables)
                {
                    copy.PowerCables.Add(cable.Clone());
                }
            }

            return copy;
        }
    }

    [Serializable]
    public class PowerCableCellData
    {
        [JsonProperty("position")]
        public Int3 Position;

        [JsonProperty("tier")]
        public CableTier Tier = CableTier.Tier1_Copper;

        public PowerCableCellData() { }

        public PowerCableCellData(Vector3Int position, CableTier tier)
        {
            Position = position;
            Tier = tier;
        }

        public PowerCableCellData Clone() => new PowerCableCellData
        {
            Position = Position,
            Tier = Tier
        };
    }

    [Serializable]
    public class PlacedBlockData
    {
        [JsonProperty("blockId")]
        public string BlockId;

        [JsonProperty("position")]
        public Int3 Position;

        [JsonProperty("rotation")]
        public Int3 Rotation;

        [JsonProperty("colorHex")]
        public string ColorHex = "#4A5568";

        [JsonProperty("mirrored", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool IsMirrored;

        public PlacedBlockData() { }

        public PlacedBlockData(string blockId, Vector3Int position, Vector3Int rotation, Color color, bool isMirrored = false)
        {
            BlockId = blockId;
            Position = position;
            Rotation = ((Int3)rotation).NormalizedRotation90();
            ColorHex = ToHex(color);
            IsMirrored = isMirrored;
        }

        public Color GetColor()
        {
            if (!string.IsNullOrEmpty(ColorHex) && ColorUtility.TryParseHtmlString(ColorHex, out Color parsed))
            {
                return parsed;
            }
            return new Color(0.29f, 0.33f, 0.41f, 1f); // Default #4A5568
        }

        public void SetColor(Color color)
        {
            ColorHex = ToHex(color);
        }

        public static string ToHex(Color color) => $"#{ColorUtility.ToHtmlStringRGB(color)}";

        public PlacedBlockData Clone() => new PlacedBlockData
        {
            BlockId = BlockId,
            Position = Position,
            Rotation = Rotation,
            ColorHex = ColorHex,
            IsMirrored = IsMirrored
        };
    }
}