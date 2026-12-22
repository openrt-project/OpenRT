using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Graphics;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// One section in a region, written in a skin as "id" (its own height), "id:fill" (the space left),
    /// "id:180" (pixels) or "id:0.3" (a fraction of the region).
    /// </summary>
    public class SectionSlot
    {
        public string Id { get; }

        /// <summary>Pixels when 1 or more, a fraction of the region below 1; null for the section's own height.</summary>
        public float? Height { get; }

        public bool Fill { get; }

        public SectionSlot(string id, float? height = null, bool fill = false)
        {
            Id = id;
            Height = height;
            Fill = fill;
        }

        public static SectionSlot Parse(string spec)
        {
            int colon = spec.IndexOf(':');
            if (colon < 0) return new SectionSlot(spec.Trim());

            string id = spec[..colon].Trim();
            string size = spec[(colon + 1)..].Trim();
            if (size.Equals("fill", StringComparison.OrdinalIgnoreCase)) return new SectionSlot(id, fill: true);
            if (float.TryParse(size, NumberStyles.Float, CultureInfo.InvariantCulture, out float height) && height > 0)
                return new SectionSlot(id, height);
            throw new FormatException($"ERR_UI_LAYOUT_SLOT_INVALID: '{spec}' (expected id, id:fill, id:<pixels> or id:<fraction>)");
        }

        public override string ToString() =>
            Fill ? $"{Id}:fill" : Height.HasValue ? $"{Id}:{Height.Value.ToString(CultureInfo.InvariantCulture)}" : Id;
    }

    /// <summary>
    /// The order of a screen's sections. A screen has four regions: top and bottom span the width; left
    /// and right share the middle, split by <see cref="Split"/>. Each region stacks its sections top to
    /// bottom; leaving a section out hides it. Skins write this as JSON, and code can change it with
    /// <see cref="Set"/>, <see cref="Move"/> and <see cref="Hide"/>.
    /// </summary>
    [JsonConverter(typeof(ScreenLayoutConverter))]
    public class ScreenLayout
    {
        public static readonly string[] RegionNames = { "top", "left", "right", "bottom" };

        private readonly Dictionary<string, List<SectionSlot>> regions = RegionNames.ToDictionary(r => r, _ => new List<SectionSlot>());

        /// <summary>Width of the left region as a fraction of the middle.</summary>
        public float Split { get; set; } = 0.5f;

        public IReadOnlyList<SectionSlot> Region(string region) => regions[CheckRegion(region)];

        /// <summary>Replaces a region's sections with <paramref name="slots"/> (slot specs, in order).</summary>
        public ScreenLayout Set(string region, params string[] slots)
        {
            var list = regions[CheckRegion(region)];
            list.Clear();
            list.AddRange(slots.Select(SectionSlot.Parse));
            return this;
        }

        /// <summary>Moves a section (from wherever it is, or shows it if hidden) to <paramref name="index"/> in <paramref name="region"/>.</summary>
        public ScreenLayout Move(string id, string region, int index)
        {
            var slot = Find(id) ?? new SectionSlot(id);
            Hide(id);
            var list = regions[CheckRegion(region)];
            list.Insert(Math.Clamp(index, 0, list.Count), slot);
            return this;
        }

        public ScreenLayout Hide(string id)
        {
            foreach (var list in regions.Values) list.RemoveAll(s => s.Id == id);
            return this;
        }

        public SectionSlot? Find(string id) => regions.Values.SelectMany(l => l).FirstOrDefault(s => s.Id == id);

        public ScreenLayout Clone()
        {
            var copy = new ScreenLayout { Split = Split };
            foreach (var (name, list) in regions) copy.regions[name].AddRange(list);
            return copy;
        }

        private static string CheckRegion(string region) =>
            RegionNames.Contains(region) ? region : throw new ArgumentException($"ERR_UI_LAYOUT_REGION_UNKNOWN: '{region}' (regions: {string.Join(", ", RegionNames)})");

        /// <summary>The built-in arrangement of a screen, used when a skin does not set one.</summary>
        public static ScreenLayout Default(string screen) => screen switch
        {
            "songSelect" => new ScreenLayout { Split = 0.56f }
                .Set("top", "topbar")
                .Set("left", "hero", "difficulties", "stats", "scores:fill")
                .Set("right", "search", "status", "list:fill")
                .Set("bottom", "hints"),
            "results" => new ScreenLayout { Split = 0.44f }
                .Set("top", "header")
                .Set("left", "grade:fill", "score")
                .Set("right", "breakdown", "timing:fill")
                .Set("bottom", "actions"),
            "hud" => new ScreenLayout { Split = 0.5f }
                .Set("top", "progress")
                .Set("left", "songinfo")
                .Set("right", "score", "accuracy")
                .Set("bottom", "combo", "urbar"),
            _ => new ScreenLayout()
        };

        /// <summary>
        /// Stacks <paramref name="slots"/> down <paramref name="area"/>: fixed and fractional heights first,
        /// then each section's own height, then fill sections share what is left.
        /// </summary>
        public static List<(SectionSlot Slot, RectangleF Rect)> Stack(RectangleF area, IReadOnlyList<SectionSlot> slots, float gap, Func<string, float, float> naturalHeight)
        {
            var heights = new float[slots.Count];
            int fills = 0;
            float used = gap * Math.Max(0, slots.Count - 1);
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (slot.Fill) { fills++; continue; }
                heights[i] = slot.Height switch
                {
                    >= 1f => slot.Height.Value,
                    > 0f => slot.Height.Value * area.Height,
                    _ => naturalHeight(slot.Id, area.Width)
                };
                used += heights[i];
            }

            // A section with nothing to show (natural height 0) takes no space and no gap.
            int empty = Enumerable.Range(0, slots.Count).Count(i => !slots[i].Fill && heights[i] <= 0f);
            used -= gap * Math.Min(empty, Math.Max(0, slots.Count - 1));

            float fillHeight = fills > 0 ? Math.Max(0f, area.Height - used) / fills : 0f;
            var placed = new List<(SectionSlot, RectangleF)>(slots.Count);
            float y = area.Y;
            for (int i = 0; i < slots.Count; i++)
            {
                float h = slots[i].Fill ? fillHeight : heights[i];
                if (!slots[i].Fill && h <= 0f) continue;
                placed.Add((slots[i], new RectangleF(area.X, y, area.Width, h)));
                y += h + gap;
            }
            return placed;
        }

        /// <summary>Total natural height of a region's sections (with gaps), for sizing top and bottom bars.</summary>
        public static float StackHeight(IReadOnlyList<SectionSlot> slots, float width, float gap, Func<string, float, float> naturalHeight)
        {
            var heights = slots.Select(s => s.Height is >= 1f ? s.Height.Value : naturalHeight(s.Id, width)).Where(h => h > 0f).ToList();
            return heights.Count == 0 ? 0f : heights.Sum() + gap * (heights.Count - 1);
        }
    }

    /// <summary>Reads {"split": 0.56, "left": ["hero", "scores:fill"], ...}; every array property is a region.</summary>
    public class ScreenLayoutConverter : JsonConverter<ScreenLayout>
    {
        public override ScreenLayout ReadJson(JsonReader reader, Type objectType, ScreenLayout? existingValue, bool hasExistingValue, JsonSerializer serializer)
        {
            var obj = JObject.Load(reader);
            var layout = new ScreenLayout();
            foreach (var property in obj.Properties())
            {
                if (property.Name == "split")
                {
                    layout.Split = property.Value.Value<float>();
                }
                else if (property.Value is JArray slots)
                {
                    layout.Set(property.Name, slots.Select(s => s.Value<string>() ?? "").ToArray());
                }
                else
                {
                    throw new JsonSerializationException($"ERR_UI_LAYOUT_PROPERTY_UNKNOWN: '{property.Name}' at {property.Path}");
                }
            }
            return layout;
        }

        public override void WriteJson(JsonWriter writer, ScreenLayout? value, JsonSerializer serializer)
        {
            if (value == null) { writer.WriteNull(); return; }
            writer.WriteStartObject();
            writer.WritePropertyName("split");
            writer.WriteValue(value.Split);
            foreach (var region in ScreenLayout.RegionNames)
            {
                writer.WritePropertyName(region);
                writer.WriteStartArray();
                foreach (var slot in value.Region(region)) writer.WriteValue(slot.ToString());
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
        }
    }
}
