using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SboxExport
{
    /// <summary>
    /// Writes an animator as JSON, the way the foundation reads it. What has its usual value is left out: an avatar's
    /// animator has thousands of states, conditions and curves.
    /// </summary>
    public static class SboxAnimatorJson
    {
        public static string Write(VrcAnimator a, string indent)
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            if (a.Keeps) sb.Append(indent).Append("  \"Keeps\": true,\n");
            void List<T>(string name, List<T> list, Action<T> one, bool last)
            {
                sb.Append(indent).Append("  \"").Append(name).Append("\": [");
                for (int i = 0; i < list.Count; i++) { sb.Append(i > 0 ? ",\n" : "\n").Append(indent).Append("    "); one(list[i]); }
                if (list.Count > 0) sb.Append('\n').Append(indent).Append("  ");
                sb.Append(last ? "]\n" : "],\n");
            }
            List("Values", a.Values, v => sb.Append(new Row().Text("Name", v.Name).Whole("Kind", v.Kind).Number("Default", v.Default)), false);
            List("Outputs", a.Outputs, o => sb.Append(new Row().Whole("Kind", o.Kind).Text("Name", o.Name).Whole("Part", o.Part).Number("Default", o.Default)
                .Raw("Choices", o.Choices == null ? null : "[ " + string.Join(", ", o.Choices.Select(SboxIO.Json)) + " ]")), false);
            List("Motions", a.Motions, m => sb.Append(new Row().Number("Length", m.Length).Flag("Loop", m.Loop)
                .Raw("Curves", m.Tree != 0 || m.Curves == null || m.Curves.Count == 0 ? null : "[ " + string.Join(", ", m.Curves.Select(c => new Row().Whole("Out", c.Out, -1).Raw("Keys", Numbers(c.Keys)).ToString())) + " ]")
                .Whole("Tree", m.Tree).Whole("X", m.X, -1).Whole("Y", m.Y, -1).Flag("Shared", m.Shared)
                .Raw("Children", m.Children == null ? null : "[ " + string.Join(", ", m.Children.Select(c => new Row().Whole("Motion", c.Motion, -1).Number("X", c.X).Number("Y", c.Y)
                    .Whole("By", c.By, -1).Number("Speed", c.Speed, 1f).ToString())) + " ]")), false);
            List("Layers", a.Layers, l => sb.Append(new Row().Text("Name", l.Name).Number("Weight", l.Weight, 1f).Flag("First", l.First)
                .Raw("Machines", "[ " + string.Join(", ", l.Machines.Select(m => new Row().Whole("Start", m.Start).Whole("Parent", m.Parent, -1).Raw("Enter", Steps(m.Enter)).Raw("Leave", Steps(m.Leave)).ToString())) + " ]")
                .Raw("Any", Steps(l.Any))
                .Raw("States", "[" + string.Join(",", l.States.Select(s => "\n" + indent + "      " + new Row().Text("Name", s.Name).Whole("Motion", s.Motion, -1).Number("Speed", s.Speed, 1f)
                    .Whole("SpeedBy", s.SpeedBy, -1).Whole("TimeBy", s.TimeBy, -1).Flag("Keeps", s.Keeps).Whole("Machine", s.Machine).Raw("Steps", Steps(s.Steps))
                    .Raw("Sets", s.Sets == null || s.Sets.Count == 0 ? null : "[ " + string.Join(", ", s.Sets.Select(d => new Row().Whole("Kind", d.Kind).Whole("Value", d.Value, -1)
                        .Number("Amount", d.Amount).Number("Most", d.Most).Number("Chance", d.Chance, 1f).Whole("From", d.From, -1).Raw("Range", d.Range == null ? null : Numbers(d.Range))
                        .Flag("Local", d.Local).ToString())) + " ]"))) + " ]")), true);
            sb.Append(indent).Append("}");
            return sb.ToString();
        }

        static string Steps(List<VrcAnimatorStep> steps)
        {
            if (steps == null || steps.Count == 0) return null;
            return "[ " + string.Join(", ", steps.Select(s => new Row().Whole("To", s.To, int.MinValue).Raw("If", s.If == null ? null : Numbers(s.If)).Number("After", s.After, -1f)
                .Number("Time", s.Time).Flag("Relative", s.Relative).Number("From", s.From).Flag("Self", s.Self).ToString())) + " ]";
        }

        public static string Numbers(IEnumerable<float> list) => "[" + string.Join(",", list.Select(Number)) + "]";

        /// <summary>Short, but exact enough: six digits that count.</summary>
        public static string Number(float f)
        {
            if (float.IsNaN(f) || float.IsInfinity(f)) return "0";
            if (f == 0f) return "0";
            var s = f.ToString("G6", CultureInfo.InvariantCulture);
            return s;
        }

        /// <summary>One JSON object on one line.</summary>
        sealed class Row
        {
            readonly StringBuilder sb = new StringBuilder("{");

            public Row Raw(string name, string value)
            {
                if (value == null) return this;
                sb.Append(sb.Length > 1 ? "," : "").Append('"').Append(name).Append("\":").Append(value);
                return this;
            }

            public Row Text(string name, string value) => string.IsNullOrEmpty(value) ? this : Raw(name, SboxIO.Json(value));
            public Row Whole(string name, int value, int usual = 0) => value == usual ? this : Raw(name, value.ToString(CultureInfo.InvariantCulture));
            public Row Number(string name, float value, float usual = 0f) => value == usual ? this : Raw(name, SboxAnimatorJson.Number(value));
            public Row Flag(string name, bool value) => value ? Raw(name, "true") : this;
            public override string ToString() => sb + "}";
        }
    }
}
