using System;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

namespace VoxelStarship.Core
{
    public static class BlueprintSerializer
    {
        private static readonly JsonSerializerSettings CompactSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.None,
            NullValueHandling = NullValueHandling.Ignore
        };

        private static readonly JsonSerializerSettings PrettySettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore
        };

        public static string ToJson(ShipBlueprint blueprint, bool prettyPrint = false)
        {
            if (blueprint == null) throw new ArgumentNullException(nameof(blueprint));
            return JsonConvert.SerializeObject(blueprint, prettyPrint ? PrettySettings : CompactSettings);
        }

        public static bool TryFromJson(string json, out ShipBlueprint blueprint, out string error)
        {
            blueprint = null;
            error = null;

            if (string.IsNullOrWhiteSpace(json))
            {
                error = "Blueprint JSON string is empty.";
                return false;
            }

            try
            {
                blueprint = JsonConvert.DeserializeObject<ShipBlueprint>(json);
                if (blueprint == null)
                {
                    error = "Deserialized blueprint was null.";
                    return false;
                }

                blueprint.Blocks ??= new System.Collections.Generic.List<PlacedBlockData>();
                if (string.IsNullOrWhiteSpace(blueprint.BlueprintId))
                {
                    blueprint.BlueprintId = Guid.NewGuid().ToString();
                }

                return true;
            }
            catch (Exception ex)
            {
                error = $"JSON parse error: {ex.Message}";
                return false;
            }
        }

        public static string ToBase64(ShipBlueprint blueprint)
        {
            string compactJson = ToJson(blueprint, prettyPrint: false);
            byte[] bytes = Encoding.UTF8.GetBytes(compactJson);
            return Convert.ToBase64String(bytes);
        }

        public static bool TryFromBase64(string base64, out ShipBlueprint blueprint, out string error)
        {
            blueprint = null;
            error = null;

            if (string.IsNullOrWhiteSpace(base64))
            {
                error = "Base64 string is empty.";
                return false;
            }

            try
            {
                byte[] bytes = Convert.FromBase64String(base64.Trim());
                string json = Encoding.UTF8.GetString(bytes);
                return TryFromJson(json, out blueprint, out error);
            }
            catch (FormatException ex)
            {
                error = $"Invalid Base64 format: {ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// Accepts either raw JSON or a Base64-encoded blueprint string from the clipboard.
        /// </summary>
        public static bool TryFromClipboardString(string input, out ShipBlueprint blueprint, out string error)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                blueprint = null;
                error = "Clipboard is empty.";
                return false;
            }

            string trimmed = input.Trim();
            if (trimmed.StartsWith("{"))
            {
                return TryFromJson(trimmed, out blueprint, out error);
            }

            return TryFromBase64(trimmed, out blueprint, out error);
        }

        public static void CopyToClipboard(ShipBlueprint blueprint, bool asBase64 = true)
        {
            GUIUtility.systemCopyBuffer = asBase64 ? ToBase64(blueprint) : ToJson(blueprint, prettyPrint: true);
        }
    }
}