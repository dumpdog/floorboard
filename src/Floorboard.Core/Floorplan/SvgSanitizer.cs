using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Floorboard.Core.Floorplan
{
    /// <summary>
    /// Allow-list SVG sanitiser for floor plan uploads. The panel puts the SVG into the page, so anything that can run code or load something
    /// from outside is removed: DOCTYPE/entities (rejected), script, foreignObject, image, a, animate/set, style elements, every on* attribute,
    /// every href that is not a "#fragment", and any url(...) that is not a "#fragment". Unknown elements are dropped with their subtree,
    /// elements and attributes of other namespaces (inkscape:, sodipodi:, ...) are dropped.
    /// </summary>
    public static class SvgSanitizer
    {
        public const string SvgNs = "http://www.w3.org/2000/svg";
        private const string XlinkNs = "http://www.w3.org/1999/xlink";
        private const string XmlnsNs = "http://www.w3.org/2000/xmlns/";
        private const int MaxElements = 20000;

        private static readonly HashSet<string> Elements = new HashSet<string>(StringComparer.Ordinal)
        {
            "svg", "g", "defs", "title", "desc", "rect", "circle", "ellipse", "line", "polyline", "polygon", "path", "text", "tspan",
            "use", "symbol", "clipPath", "linearGradient", "radialGradient", "stop"
        };

        private static readonly Regex UrlFn = new Regex(@"url\s*\(\s*(['""]?)\s*([^)'""]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Bad = new Regex(@"javascript\s*:|vbscript\s*:|data\s*:|@import|expression\s*\(|<\s*script|&#|\\", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public sealed class Result { public bool Ok; public string Error; public string Svg; public int Removed; }

        public static Result Sanitize(string svg)
        {
            var r = new Result();
            if (string.IsNullOrWhiteSpace(svg)) { r.Error = "svg is empty"; return r; }
            XDocument doc;
            try
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersFromEntities = 0, CloseInput = true };
                using (var sr = new StringReader(svg.TrimStart('﻿')))
                using (var xr = XmlReader.Create(sr, settings))
                    doc = XDocument.Load(xr, LoadOptions.None);
            }
            catch (XmlException ex) { r.Error = "not valid SVG/XML (DOCTYPE and entities are not allowed): " + ex.Message; return r; }
            var root = doc.Root;
            if (root == null || root.Name.LocalName != "svg" || (root.Name.NamespaceName != SvgNs && root.Name.NamespaceName != "")) { r.Error = "root element must be <svg>"; return r; }
            if (root.Attribute("viewBox") == null) { r.Error = "the root <svg> needs a viewBox"; return r; }
            if (root.DescendantsAndSelf().Count() > MaxElements) { r.Error = "too many elements (limit " + MaxElements + ")"; return r; }

            int removed = 0;
            Clean(root, ref removed, true);
            // the root may have lost nothing essential, but make sure it declares the SVG namespace so it also works as a standalone file
            if (root.Name.NamespaceName == "")
                foreach (var el in root.DescendantsAndSelf().ToList()) el.Name = XNamespace.Get(SvgNs) + el.Name.LocalName;
            r.Svg = root.ToString(SaveOptions.DisableFormatting);
            r.Removed = removed; r.Ok = true;
            return r;
        }

        private static void Clean(XElement e, ref int removed, bool isRoot)
        {
            foreach (var a in e.Attributes().ToList())
            {
                if (!KeepAttribute(a)) { a.Remove(); removed++; }
            }
            foreach (var child in e.Elements().ToList())
            {
                bool ok = (child.Name.NamespaceName == SvgNs || child.Name.NamespaceName == "") && Elements.Contains(child.Name.LocalName);
                if (!ok) { child.Remove(); removed++; continue; }
                Clean(child, ref removed, false);
            }
            // text nodes: only keep them inside text-bearing elements
            if (!(e.Name.LocalName == "text" || e.Name.LocalName == "tspan" || e.Name.LocalName == "title" || e.Name.LocalName == "desc"))
                foreach (var t in e.Nodes().OfType<XText>().ToList()) if (!string.IsNullOrWhiteSpace(t.Value)) { t.Remove(); removed++; }
            foreach (var c in e.Nodes().OfType<XComment>().ToList()) c.Remove();
            foreach (var c in e.Nodes().OfType<XProcessingInstruction>().ToList()) c.Remove();
            foreach (var c in e.Nodes().OfType<XCData>().ToList()) c.Remove();
        }

        private static bool KeepAttribute(XAttribute a)
        {
            string ns = a.Name.NamespaceName, name = a.Name.LocalName, v = a.Value ?? "";
            if (a.IsNamespaceDeclaration)
            {
                // keep only the default SVG namespace and xlink
                if (ns == XmlnsNs && (name == "xmlns")) return v == SvgNs;
                if (name == "xlink") return v == XlinkNs;
                if (name == "xmlns") return v == SvgNs;
                return false;
            }
            if (ns != "" && ns != XlinkNs && ns != "http://www.w3.org/XML/1998/namespace") return false;
            if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase)) return false;
            if (name == "href")
            {
                // only in-document references; it also removes data:, http:, javascript:
                return v.Length > 1 && v[0] == '#' && !Bad.IsMatch(v);
            }
            if (Bad.IsMatch(v)) return false;
            foreach (Match m in UrlFn.Matches(v)) if (!m.Groups[2].Value.Trim().StartsWith("#", StringComparison.Ordinal)) return false;
            return true;
        }
    }
}
