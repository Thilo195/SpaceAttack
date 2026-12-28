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
            if (!string.IsNullOrEmpty(ColorHex))
            {
                if (TryParseHexFast(ColorHex, out Color fast))
                    return fast;
                if (ColorUtility.TryParseHtmlString(ColorHex, out Color parsed))
                    return parsed;
            }
            return new Color(0.29f, 0.33f, 0.41f, 1f); // Default #4A5568
        }

        private static bool TryParseHexFast(string hex, out Color color)
        {
            int len = hex.Length;
            int offset = (len > 0 && hex[0] == '#') ? 1 : 0;
            int digits = len - offset;
            if (digits != 6 && digits != 8)
            {
                color = default;
                return false;
            }

            int r = ParseHexByte(hex, offset);
            int g = ParseHexByte(hex, offset + 2);
            int b = ParseHexByte(hex, offset + 4);
            int a = digits == 8 ? ParseHexByte(hex, offset + 6) : 255;
            if ((r | g | b | a) < 0)
            {
                color = default;
                return false;
            }

            const float inv255 = 1f / 255f;
            color = new Color(r * inv255, g * inv255, b * inv255, a * inv255);
            return true;
        }

        private static int ParseHexByte(string s, int index)
        {
            int hi = HexVal(s[index]);
            int lo = HexVal(s[index + 1]);
            return (hi < 0 || lo < 0) ? -1 : ((hi << 4) | lo);
        }

        private static int HexVal(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            return -1;
        }

        public void SetColor(Color color)
        {
            ColorHex = ToHex(color);
        }

        public static string ToHex(Color color)
        {
            byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(color.r * 255f), 0, 255);
            byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(color.g * 255f), 0, 255);
            byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(color.b * 255f), 0, 255);
            return $"#{r:X2}{g:X2}{b:X2}";
        }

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