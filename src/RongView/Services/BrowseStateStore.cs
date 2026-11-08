using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Xml;

namespace RongView
{
    internal sealed class RecentLocation
    {
        internal string Folder, Image, Sort;
    }
    internal sealed class BrowseState
    {
        internal bool Exists, Remember = true, Thumbnails = true, Sidebar, Maximized;
        internal double Left = double.NaN, Top = double.NaN, Width = 1180, Height = 760, SidebarWidth = 280;
        internal readonly List<RecentLocation> Recent = new List<RecentLocation>();

        internal void Record(string folder, string image, string sort)
        {
            if (!Remember || string.IsNullOrWhiteSpace(folder)) return;
            Recent.RemoveAll(r => string.Equals(r.Folder, folder, StringComparison.OrdinalIgnoreCase));
            Recent.Insert(0, new RecentLocation { Folder = folder, Image = image ?? "", Sort = sort });
            if (Recent.Count > 10) Recent.RemoveRange(10, Recent.Count - 10);
        }
    }

    internal static class BrowseStateStore
    {
        internal static BrowseState Load(string path)
        {
            var state = new BrowseState();
            try
            {
                if (!File.Exists(path)) return state;
                if (new FileInfo(path).Length > 65536) throw new InvalidDataException("Browsing state exceeds its size limit.");
                var xml = new XmlDocument { XmlResolver = null };
                using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })) xml.Load(reader);
                var root = xml.DocumentElement;
                if (root == null || root.Name != "browse" || root.GetAttribute("version") != "1") throw new InvalidDataException("Invalid browsing state.");
                state.Exists = true;
                state.Remember = root.GetAttribute("remember") != "false";
                state.Thumbnails = root.GetAttribute("thumbnails") != "false";
                state.Sidebar = root.GetAttribute("sidebar") == "true";
                state.Maximized = root.GetAttribute("maximized") == "true";
                state.Left = Number(root, "left", double.NaN, -100000, 100000);
                state.Top = Number(root, "top", double.NaN, -100000, 100000);
                state.Width = Number(root, "width", 1180, 780, 12000);
                state.Height = Number(root, "height", 760, 500, 8000);
                state.SidebarWidth = Number(root, "sidebarWidth", 280, 220, 480);
                if (state.Remember)
                    foreach (XmlElement item in root.SelectNodes("recent"))
                    {
                        var folder = item.GetAttribute("folder"); var image = item.GetAttribute("image");
                        if (state.Recent.Count == 10) break;
                        if (!Path.IsPathRooted(folder) || folder.Length > 4096 || image.Length > 4096) continue;
                        if (state.Recent.Any(r => string.Equals(r.Folder, folder, StringComparison.OrdinalIgnoreCase))) continue;
                        if (!string.IsNullOrEmpty(image) && !string.Equals(Path.GetDirectoryName(image), folder, StringComparison.OrdinalIgnoreCase)) image = "";
                        var sort = item.GetAttribute("sort");
                        state.Recent.Add(new RecentLocation { Folder = folder, Image = image, Sort = FolderCatalogService.IsValidSortMode(sort) ? sort : FolderCatalogService.NameAscending });
                    }
            }
            catch (Exception ex) { RongViewDiagnostics.LogException("BrowsingState.Load", ex); return new BrowseState(); }
            return state;
        }

        private static double Number(XmlElement root, string name, double fallback, double minimum, double maximum)
        {
            double value;
            return double.TryParse(root.GetAttribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value) && value >= minimum && value <= maximum ? value : fallback;
        }

        internal static bool Save(string path, BrowseState state)
        {
            var temporary = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var writer = XmlWriter.Create(temporary, new XmlWriterSettings { Indent = true, Encoding = new System.Text.UTF8Encoding(false) }))
                {
                    writer.WriteStartElement("browse"); writer.WriteAttributeString("version", "1");
                    Write(writer, "remember", state.Remember); Write(writer, "thumbnails", state.Thumbnails); Write(writer, "sidebar", state.Sidebar); Write(writer, "maximized", state.Maximized);
                    Write(writer, "left", state.Left); Write(writer, "top", state.Top); Write(writer, "width", state.Width); Write(writer, "height", state.Height); Write(writer, "sidebarWidth", state.SidebarWidth);
                    if (state.Remember) foreach (var item in state.Recent.Take(10))
                    {
                        writer.WriteStartElement("recent"); writer.WriteAttributeString("folder", item.Folder); writer.WriteAttributeString("image", item.Image); writer.WriteAttributeString("sort", item.Sort); writer.WriteEndElement();
                    }
                    writer.WriteEndElement();
                }
                if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
                return true;
            }
            catch (Exception ex) { RongViewDiagnostics.LogException("BrowsingState.Save", ex); return false; }
        }
        private static void Write(XmlWriter writer, string key, object value)
        {
            writer.WriteAttributeString(key, value is bool ? ((bool)value ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        internal static Rect ClampToWorkArea(Rect bounds, Rect area)
        {
            var width = Math.Min(Math.Max(bounds.Width, 780), area.Width);
            var height = Math.Min(Math.Max(bounds.Height, 500), area.Height);
            return new Rect(Math.Max(area.Left, Math.Min(bounds.Left, area.Right - width)), Math.Max(area.Top, Math.Min(bounds.Top, area.Bottom - height)), width, height);
        }
    }
}
