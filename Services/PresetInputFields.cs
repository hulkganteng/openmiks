using System.Globalization;
using System.Reflection;
using System.Windows.Media;
using System.Xml.Linq;
using Openmiks.Models;

namespace Openmiks.Services
{
    // Everything about an input that a .vmix preset keeps beyond the basics PresetService writes:
    // source paths and devices, transform, chroma key, colour correction, audio processing and
    // routing, marks, clock mode, title fields and the 10 layers.
    public static class PresetInputFields
    {
        private static readonly string[] Persisted =
        {
            nameof(InputItem.FilePath), nameof(InputItem.TitleTemplatePath), nameof(InputItem.WebUrl),
            nameof(InputItem.CameraDeviceName), nameof(InputItem.CameraResolution), nameof(InputItem.CameraFps),
            nameof(InputItem.AudioDeviceName), nameof(InputItem.PtzIpAddress), nameof(InputItem.PlayoutFolder),
            nameof(InputItem.SlideshowIntervalSeconds), nameof(InputItem.ShufflePlayout), nameof(InputItem.IsLoop),
            nameof(InputItem.ForceFfmpegVideo),
            nameof(InputItem.PanX), nameof(InputItem.PanY), nameof(InputItem.ZoomX), nameof(InputItem.ZoomY),
            nameof(InputItem.Rotation), nameof(InputItem.CropLeft), nameof(InputItem.CropRight),
            nameof(InputItem.CropTop), nameof(InputItem.CropBottom),
            nameof(InputItem.EnableChromaKey), nameof(InputItem.ChromaSimilarity), nameof(InputItem.ChromaSmoothness),
            nameof(InputItem.ChromaSpill),
            nameof(InputItem.CcBrightness), nameof(InputItem.CcContrast), nameof(InputItem.CcSaturation),
            nameof(InputItem.CcHue), nameof(InputItem.CcGamma),
            nameof(InputItem.AudioBusses), nameof(InputItem.GainDb), nameof(InputItem.AudioDelayMs),
            nameof(InputItem.EqEnabled), nameof(InputItem.EqLowDb), nameof(InputItem.EqMidDb), nameof(InputItem.EqHighDb),
            nameof(InputItem.GateEnabled), nameof(InputItem.GateThresholdDb),
            nameof(InputItem.CompressorEnabled), nameof(InputItem.CompThresholdDb), nameof(InputItem.CompRatio),
            nameof(InputItem.AudioFollowsVideo),
            nameof(InputItem.MarkIn), nameof(InputItem.MarkOut), nameof(InputItem.ClockMode), nameof(InputItem.CountdownDuration),
        };

        private static PropertyInfo Prop(string name) => typeof(InputItem).GetProperty(name)!;

        public static void Write(XElement el, InputItem item)
        {
            foreach (var name in Persisted)
            {
                object? v = Prop(name).GetValue(item);
                if (v == null) continue; // unset Mark In/Out
                el.SetAttributeValue(Attr(name), Format(v));
            }
            el.SetAttributeValue("chromaColor", item.ChromaKeyColor.ToString());

            foreach (var (field, text) in item.TitleTexts)
                el.Add(new XElement("text", new XAttribute("name", field), new XAttribute("value", text)));

            foreach (var layer in item.Layers.Where(l => l.IsUsed))
            {
                el.Add(new XElement("layer",
                    new XAttribute("index", layer.Index), new XAttribute("key", layer.InputKey),
                    new XAttribute("on", layer.IsOn),
                    new XAttribute("x", Format(layer.X)), new XAttribute("y", Format(layer.Y)),
                    new XAttribute("w", Format(layer.Width)), new XAttribute("h", Format(layer.Height))));
            }
        }

        public static void Read(XElement el, InputItem item)
        {
            foreach (var name in Persisted)
            {
                string? raw = el.Attribute(Attr(name))?.Value;
                if (raw == null) continue;
                var prop = Prop(name);
                if (TryParse(raw, prop.PropertyType, out object? value)) prop.SetValue(item, value);
            }
            string? chroma = el.Attribute("chromaColor")?.Value;
            if (!string.IsNullOrEmpty(chroma))
            {
                try { item.ChromaKeyColor = (Color)ColorConverter.ConvertFromString(chroma); } catch { }
            }

            foreach (var t in el.Elements("text"))
            {
                string? field = t.Attribute("name")?.Value;
                if (!string.IsNullOrEmpty(field)) item.SetTitleText(field, t.Attribute("value")?.Value ?? string.Empty);
            }

            foreach (var l in el.Elements("layer"))
            {
                if (!int.TryParse(l.Attribute("index")?.Value, out int index) || item.GetLayer(index) is not { } layer) continue;
                layer.InputKey = l.Attribute("key")?.Value ?? string.Empty;
                layer.IsOn = !bool.TryParse(l.Attribute("on")?.Value, out bool on) || on;
                layer.SetRect(Num(l, "x", 0), Num(l, "y", 0), Num(l, "w", 1), Num(l, "h", 1));
            }
        }

        // camelCase attribute names, like the ones PresetService already writes.
        private static string Attr(string name) => char.ToLowerInvariant(name[0]) + name[1..];

        private static double Num(XElement e, string attr, double fallback) =>
            double.TryParse(e.Attribute(attr)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : fallback;

        private static string Format(object v) => v switch
        {
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            TimeSpan t => t.ToString("c", CultureInfo.InvariantCulture),
            bool b => b ? "True" : "False",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => v.ToString() ?? string.Empty,
        };

        private static bool TryParse(string raw, Type type, out object? value)
        {
            Type t = Nullable.GetUnderlyingType(type) ?? type;
            value = null;
            if (t == typeof(string)) { value = raw; return true; }
            if (t == typeof(bool) && bool.TryParse(raw, out bool b)) { value = b; return true; }
            if (t == typeof(int) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i)) { value = i; return true; }
            if (t == typeof(double) && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) { value = d; return true; }
            if (t == typeof(TimeSpan) && TimeSpan.TryParse(raw, CultureInfo.InvariantCulture, out TimeSpan ts)) { value = ts; return true; }
            if (t.IsEnum && Enum.TryParse(t, raw, true, out object? e)) { value = e; return true; }
            return false;
        }
    }
}
