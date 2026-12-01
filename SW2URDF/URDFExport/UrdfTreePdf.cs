using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SW2URDF.URDFExport
{
    /// <summary>
    /// One box (link) or ellipse (joint) of the tree drawing. Joint is the joint of the arrow that leads into this
    /// node (for a joint node: the joint itself); Label the lines written next to that arrow (the origin, on the
    /// arrow into a joint node).
    /// </summary>
    public class UrdfTreeNode
    {
        public string Kind { get; }
        public string Name { get; }
        public UrdfTreeJoint Joint { get; }
        public int Depth { get; }
        public List<UrdfTreeNode> Children { get; } = new List<UrdfTreeNode>();
        public bool IsBox => Kind == "link";
        public List<string> Label { get; }
        public double NodeWidth { get; }
        public double Left { get; set; }
        public double Right { get; set; }
        public double X { get; set; }

        public UrdfTreeNode(string kind, string name, UrdfTreeJoint joint, int depth)
        {
            Kind = kind;
            Name = name;
            Joint = joint;
            Depth = depth;
            Label = kind == "joint" ? UrdfTreePdf.OriginLabel(joint) : new List<string>();
            NodeWidth = UrdfTreePdf.TextWidth(name, UrdfTreePdf.NameSize) + (IsBox ? 16 : 26);
            double labelWidth = Label.Count > 0 ? Label.Max(l => UrdfTreePdf.TextWidth(l, UrdfTreePdf.LabelSize)) : 0;
            Left = NodeWidth / 2.0;
            Right = Math.Max(NodeWidth / 2.0, 6 + labelWidth);
        }
    }

    /// <summary>The laid out drawing: the nodes with absolute x, the top of each row, the page size and the
    /// problem lines under the tree.</summary>
    public class UrdfTreeLayout
    {
        public List<UrdfTreeNode> Nodes = new List<UrdfTreeNode>();
        public List<double> Rows = new List<double>();
        public double Width, Height, TreeBottom;
        public List<KeyValuePair<UrdfTreeFinding, string>> ProblemLines = new List<KeyValuePair<UrdfTreeFinding, string>>();
        public Dictionary<string, string> Level = new Dictionary<string, string>();
    }

    /// <summary>
    /// The tree drawing of a URDF as a one-page PDF (issue 299), laid out like ROS urdf_to_graphviz: root at the
    /// top, every link a box, every joint a blue ellipse between its parent and child link, the joint origin
    /// (xyz, rpy) written next to the arrow into the joint. Links or joints with an error are drawn red, with a
    /// warning orange, and the problems are listed under the tree. A port of scripts/urdf_tree.py: for the same
    /// URDF and findings it writes the same bytes. Uses the PDF base fonts (Helvetica), so no font is embedded;
    /// text outside Latin-1 shows as "?".
    /// </summary>
    public static class UrdfTreePdf
    {
        public const double NameSize = 10, LabelSize = 7.5, NodeHeight = 24, Gap = 22, Pad = 36;
        public const double Line = LabelSize + 2.5;
        public const double MaxPage = 14000.0;
        public const string Producer = "SW2URDF urdf_tree";

        private static readonly double[] Red = { 0.82, 0.16, 0.16 };
        private static readonly double[] Orange = { 0.85, 0.5, 0.0 };
        private static readonly double[] Black = { 0, 0, 0 };
        private static readonly double[] Grey = { 0.45, 0.45, 0.45 };
        private static readonly double[] Blue = { 0, 0, 1 };

        private const string HelveticaCharacters =
            " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~";

        private static readonly int[] HelveticaWidths =
        {
            278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,
            556, 556, 556, 556, 556, 556, 556, 556, 556, 556,
            278, 278, 584, 584, 584, 556, 1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722,
            778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556, 333, 556, 556, 500,
            556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500,
            500, 500, 334, 260, 334, 584,
        };

        /// <summary>The characters of a text as code points (a surrogate pair is one character, as in Python).</summary>
        private static IEnumerable<int> CodePoints(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    yield return char.ConvertToUtf32(text[i], text[i + 1]);
                    i++;
                }
                else
                {
                    yield return text[i];
                }
            }
        }

        /// <summary>Width of a text in Helvetica (other characters count as 556/1000 em).</summary>
        public static double TextWidth(string text, double size, bool bold = false)
        {
            int sum = 0;
            foreach (int c in CodePoints(text))
            {
                int index = c < 128 ? HelveticaCharacters.IndexOf((char)c) : -1;
                sum += index >= 0 ? HelveticaWidths[index] : 556;
            }
            double width = sum * size / 1000.0;
            return width * (bold ? 1.12 : 1.0);
        }

        /// <summary>Splits text into lines no wider than width (at spaces or path separators; long words are cut).</summary>
        public static List<string> Wrap(string text, double width, double size)
        {
            List<string> lines = new List<string>();
            string current = "";
            foreach (Match match in Regex.Matches(text, @"[^ \\/]*[ \\/]?"))
            {
                string token = match.Value;
                if (token.Length == 0)
                {
                    continue;
                }
                if (current.Length > 0 && TextWidth(current + token, size) > width)
                {
                    lines.Add(current.TrimEnd());
                    current = "    ";
                }
                while (TextWidth(current + token, size) > width && token.Length > 1)
                {
                    int cut = token.Length;
                    while (cut > 1 && TextWidth(current + token.Substring(0, cut), size) > width)
                    {
                        cut--;
                    }
                    lines.Add(current + token.Substring(0, cut));
                    current = "    ";
                    token = token.Substring(cut);
                }
                current += token;
            }
            if (current.Trim().Length > 0)
            {
                lines.Add(current.TrimEnd());
            }
            return lines;
        }

        /// <summary>The edge label of ROS urdf_to_graphviz: the joint origin, numbers as C++ streams print them.</summary>
        public static List<string> OriginLabel(UrdfTreeJoint joint)
        {
            System.Xml.Linq.XElement origin = joint.Element.Element("origin");
            List<string> lines = new List<string>();
            foreach (string attribute in new[] { "xyz", "rpy" })
            {
                string text = origin == null ? "0 0 0" : ((string)origin.Attribute(attribute) ?? "0 0 0");
                double[] values = UrdfTree.Numbers(text, 3);
                lines.Add(attribute + ": " + (values != null
                    ? string.Join(" ", values.Select(v => UrdfTree.FormatG(v + 0.0)))
                    : text));
            }
            return lines;
        }

        /// <summary>The drawing's nodes, link -> joint -> link: one tree per root, then links that cannot be reached
        /// from a root (each its own tree).</summary>
        public static List<UrdfTreeNode> TreeNodes(UrdfTree robot)
        {
            Dictionary<string, List<UrdfTreeJoint>> children = robot.Children();
            HashSet<string> seen = new HashSet<string>();

            UrdfTreeNode Build(string name, UrdfTreeJoint joint, int depth)
            {
                seen.Add(name);
                UrdfTreeNode node = new UrdfTreeNode("link", name, joint, depth);
                if (children.TryGetValue(name, out List<UrdfTreeJoint> joints))
                {
                    foreach (UrdfTreeJoint j in joints)
                    {
                        if (seen.Contains(j.Child))
                        {
                            continue;
                        }
                        UrdfTreeNode jointNode = new UrdfTreeNode("joint", j.Name, j, depth + 1);
                        jointNode.Children.Add(Build(j.Child, j, depth + 2));
                        node.Children.Add(jointNode);
                    }
                }
                return node;
            }

            List<UrdfTreeNode> trees = robot.Roots().Select(root => Build(root, null, 0)).ToList();
            foreach (string name in robot.LinkNames)
            {
                if (name.Length > 0 && !seen.Contains(name))
                {
                    List<UrdfTreeJoint> parentJoints = robot.ParentJoints().Get(name);
                    trees.Add(Build(name, parentJoints != null && parentJoints.Count > 0 ? parentJoints[0] : null, 0));
                }
            }
            return trees;
        }

        /// <summary>Sets each child's x relative to its parent and the parent's left/right extents (tidy tree).</summary>
        public static void Place(UrdfTreeNode node)
        {
            if (node.Children.Count == 0)
            {
                return;
            }
            foreach (UrdfTreeNode child in node.Children)
            {
                Place(child);
            }
            double offset = 0.0;
            for (int index = 0; index < node.Children.Count; index++)
            {
                UrdfTreeNode child = node.Children[index];
                if (index > 0)
                {
                    UrdfTreeNode previous = node.Children[index - 1];
                    offset += previous.Right + Gap + child.Left;
                }
                child.X = offset;
            }
            double shift = (node.Children[0].X + node.Children[node.Children.Count - 1].X) / 2.0;
            foreach (UrdfTreeNode child in node.Children)
            {
                child.X -= shift;
            }
            node.Left = Math.Max(node.Left, node.Children.Max(child => child.Left - child.X));
            node.Right = Math.Max(node.Right, node.Children.Max(child => child.Right + child.X));
        }

        private static void Absolute(UrdfTreeNode node, double x, List<UrdfTreeNode> output)
        {
            node.X = x;
            output.Add(node);
            foreach (UrdfTreeNode child in node.Children)
            {
                Absolute(child, x + child.X, output);
            }
        }

        private static string Key(string kind, string name)
        {
            return kind + "\n" + name;
        }

        public static UrdfTreeLayout LayOut(UrdfTree robot, IList<UrdfTreeFinding> findings)
        {
            UrdfTreeLayout layout = new UrdfTreeLayout();
            List<UrdfTreeNode> trees = TreeNodes(robot);
            foreach (UrdfTreeNode tree in trees)
            {
                Place(tree);
            }
            double x = Pad;
            foreach (UrdfTreeNode tree in trees)
            {
                Absolute(tree, x + tree.Left, layout.Nodes);
                x += tree.Left + tree.Right + Gap * 2;
            }
            double treeWidth = x - Gap * 2 + Pad;

            int depthCount = layout.Nodes.Select(n => n.Depth).DefaultIfEmpty(0).Max() + 1;
            double y = 58;
            for (int depth = 0; depth < depthCount; depth++)
            {
                if (depth > 0)
                {
                    int labelLines = layout.Nodes.Where(n => n.Depth == depth).Select(n => n.Label.Count)
                        .DefaultIfEmpty(0).Max();
                    y += 10 + labelLines * Line + 8;
                }
                layout.Rows.Add(y);
                y += NodeHeight;
            }
            layout.TreeBottom = y + Pad;

            foreach (UrdfTreeFinding finding in findings)
            {
                string key = Key(finding.Kind, finding.Name);
                if (!layout.Level.TryGetValue(key, out string level) || level != UrdfTreeFinding.Error)
                {
                    layout.Level[key] = finding.Level;
                }
            }
            IEnumerable<UrdfTreeFinding> problems = findings
                .OrderBy(f => f.Level != UrdfTreeFinding.Error)
                .ThenBy(f => f.Kind, StringComparer.Ordinal)
                .ThenBy(f => f.Name, StringComparer.Ordinal);
            layout.Width = Math.Max(Math.Max(treeWidth, TextWidth(Title(robot), 14, true) + Pad * 2), 600);
            foreach (UrdfTreeFinding finding in problems)
            {
                foreach (string line in Wrap(finding.ToString(), layout.Width - Pad * 2, LabelSize + 0.5))
                {
                    layout.ProblemLines.Add(new KeyValuePair<UrdfTreeFinding, string>(finding, line));
                }
            }
            layout.Height = layout.TreeBottom +
                (layout.ProblemLines.Count > 0 ? layout.ProblemLines.Count * (Line + 1) + 24 : 0);
            return layout;
        }

        private static string Title(UrdfTree robot)
        {
            return string.IsNullOrEmpty(robot.Name) ? "?" : robot.Name;
        }

        /// <summary>The PDF of the tree, as bytes.</summary>
        public static byte[] Build(UrdfTree robot, IList<UrdfTreeFinding> findings)
        {
            UrdfTreeLayout layout = LayOut(robot, findings);
            Canvas canvas = new Canvas(layout.Height);
            int errors = findings.Count(f => f.Level == UrdfTreeFinding.Error);
            int warnings = findings.Count(f => f.Level == UrdfTreeFinding.Warning);
            canvas.Text(Pad, 28, Title(robot), 14, true, Black);
            canvas.Text(Pad, 44, Path.GetFileName(robot.Path) + "  -  " + robot.Links.Count + " links, " +
                robot.Joints.Count + " joints, " + errors + " errors, " + warnings + " warnings", 8.5, false, Grey);

            double[] StateColour(string kind, string name, double[] fallback)
            {
                layout.Level.TryGetValue(Key(kind, name), out string state);
                return state == UrdfTreeFinding.Error ? Red : state == UrdfTreeFinding.Warning ? Orange : fallback;
            }

            List<string> roots = robot.Roots();
            foreach (UrdfTreeNode node in layout.Nodes)
            {
                double top = layout.Rows[node.Depth];
                foreach (UrdfTreeNode child in node.Children)
                {
                    double childTop = layout.Rows[child.Depth];
                    double bus = top + NodeHeight + 8;
                    double[] colour = child.Joint != null ? StateColour("joint", child.Joint.Name, Black) : Black;
                    canvas.Line(new[] { node.X, top + NodeHeight, node.X, bus, child.X, bus, child.X, childTop - 1 },
                        colour, colour != Black ? 1.6 : 0.8);
                    canvas.ArrowHead(child.X, childTop, colour);
                    for (int index = 0; index < child.Label.Count; index++)
                    {
                        canvas.Text(child.X + 6, bus + 4 + (index + 1) * Line - 2, child.Label[index], LabelSize, false,
                            colour);
                    }
                }
                bool detachedNode = node.Depth == 0 && !roots.Contains(node.Name);
                double[] fallback = node.Kind == "joint" ? Blue : Black;
                double[] rgb = StateColour(node.Kind, node.Name, fallback);
                double thick = rgb != Black && rgb != Blue ? 1.8 : 0.9;
                if (node.IsBox)
                {
                    canvas.Rect(node.X - node.NodeWidth / 2.0, top, node.NodeWidth, NodeHeight, rgb, thick, detachedNode);
                }
                else
                {
                    canvas.Ellipse(node.X, top + NodeHeight / 2.0, node.NodeWidth / 2.0, NodeHeight / 2.0, rgb, thick,
                        detachedNode);
                }
                canvas.Text(node.X - TextWidth(node.Name, NameSize) / 2.0, top + NodeHeight / 2.0 + 3.6, node.Name,
                    NameSize, false, rgb);
                if (detachedNode && node.Joint != null)
                {
                    canvas.Text(node.X + 6, top - 4, "(parent link \"" + node.Joint.Parent + "\" missing)", LabelSize,
                        false, Red);
                }
            }

            double lineY = layout.TreeBottom;
            foreach (KeyValuePair<UrdfTreeFinding, string> line in layout.ProblemLines)
            {
                lineY += Line + 1;
                canvas.Text(Pad, lineY, line.Value, LabelSize + 0.5, false,
                    line.Key.Level == UrdfTreeFinding.Error ? Red : Orange);
            }

            double scale = Math.Min(1.0, Math.Min(MaxPage / layout.Width, MaxPage / layout.Height));
            string content = F(scale, 5) + " 0 0 " + F(scale, 5) + " 0 0 cm\n" + string.Join("\n", canvas.Ops);
            return PdfFile(layout.Width * scale, layout.Height * scale, content, Title(robot) == "?" ? "URDF tree" : robot.Name);
        }

        /// <summary>Checks the robot and writes its tree PDF. Returns the findings.</summary>
        public static List<UrdfTreeFinding> Write(UrdfTree robot, string pdfPath)
        {
            List<UrdfTreeFinding> findings = robot.Check();
            File.WriteAllBytes(pdfPath, Build(robot, findings));
            return findings;
        }

        private static string F(double value, int decimals)
        {
            return UrdfTree.FormatFixed(value, decimals);
        }

        /// <summary>A text for a PDF string: Latin-1 ("?" for other characters), with \ ( ) escaped.</summary>
        public static string PdfString(string value)
        {
            StringBuilder text = new StringBuilder();
            foreach (int c in CodePoints(value))
            {
                char latin = c < 256 ? (char)c : '?';
                if (latin == '\\' || latin == '(' || latin == ')')
                {
                    text.Append('\\');
                }
                text.Append(latin);
            }
            return text.ToString();
        }

        private static readonly Encoding Latin1 = Encoding.GetEncoding(28591);

        private static byte[] PdfFile(double width, double height, string content, string title)
        {
            byte[] stream = Latin1.GetBytes(content);
            List<byte[]> objects = new List<byte[]>
            {
                Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
                Ascii("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
                Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + F(width, 2) + " " + F(height, 2) +
                    "] /Contents 4 0 R /Resources << /Font << /F1 5 0 R /F2 6 0 R >> >> >>"),
                Concat(Ascii("<< /Length " + stream.Length + " >>\nstream\n"), stream, Ascii("\nendstream")),
                Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
                Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
                Latin1.GetBytes("<< /Title (" + PdfString(title) + ") /Producer (" + Producer + ") >>"),
            };
            using (MemoryStream output = new MemoryStream())
            {
                void Put(byte[] bytes) => output.Write(bytes, 0, bytes.Length);
                Put(Ascii("%PDF-1.4\n"));
                Put(new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' });
                List<long> offsets = new List<long>();
                for (int number = 1; number <= objects.Count; number++)
                {
                    offsets.Add(output.Length);
                    Put(Ascii(number + " 0 obj\n"));
                    Put(objects[number - 1]);
                    Put(Ascii("\nendobj\n"));
                }
                long xref = output.Length;
                StringBuilder tail = new StringBuilder();
                tail.Append("xref\n0 " + (objects.Count + 1) + "\n0000000000 65535 f \n");
                foreach (long offset in offsets)
                {
                    tail.Append(offset.ToString("D10", System.Globalization.CultureInfo.InvariantCulture) + " 00000 n \n");
                }
                tail.Append("trailer\n<< /Size " + (objects.Count + 1) + " /Root 1 0 R /Info " + objects.Count +
                    " 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
                Put(Ascii(tail.ToString()));
                return output.ToArray();
            }
        }

        private static byte[] Ascii(string text)
        {
            return Encoding.ASCII.GetBytes(text);
        }

        private static byte[] Concat(params byte[][] parts)
        {
            return parts.SelectMany(p => p).ToArray();
        }

        /// <summary>Collects PDF drawing operators in a top-left coordinate system (y grows downwards).</summary>
        private class Canvas
        {
            private readonly double height;
            public List<string> Ops { get; } = new List<string>();

            public Canvas(double height)
            {
                this.height = height;
            }

            private double Y(double value)
            {
                return height - value;
            }

            private void Colour(double[] rgb, bool stroke = true)
            {
                Ops.Add(F(rgb[0], 3) + " " + F(rgb[1], 3) + " " + F(rgb[2], 3) + (stroke ? " RG" : " rg"));
            }

            private void Pen(double width, bool dash)
            {
                Ops.Add(F(width, 2) + " w " + (dash ? "[3 2] 0 d" : "[] 0 d"));
            }

            /// <summary>A polyline through the points x0, y0, x1, y1, ...</summary>
            public void Line(double[] points, double[] rgb, double width, bool dash = false)
            {
                Colour(rgb);
                Pen(width, dash);
                StringBuilder path = new StringBuilder();
                for (int i = 0; i < points.Length; i += 2)
                {
                    if (i > 0)
                    {
                        path.Append(' ');
                    }
                    path.Append(F(points[i], 2) + " " + F(Y(points[i + 1]), 2) + (i == 0 ? " m" : " l"));
                }
                Ops.Add(path + " S");
            }

            public void ArrowHead(double x, double y, double[] rgb)
            {
                Colour(rgb, false);
                Ops.Add(F(x, 2) + " " + F(Y(y), 2) + " m " + F(x - 3.2, 2) + " " + F(Y(y - 7), 2) + " l " +
                    F(x + 3.2, 2) + " " + F(Y(y - 7), 2) + " l f");
            }

            public void Ellipse(double cx, double cy, double rx, double ry, double[] rgb, double width, bool dash)
            {
                const double k = 0.5523;
                cy = Y(cy);
                Colour(rgb);
                Pen(width, dash);
                double[] v =
                {
                    cx + rx, cy,
                    cx + rx, cy + k * ry, cx + k * rx, cy + ry, cx, cy + ry,
                    cx - k * rx, cy + ry, cx - rx, cy + k * ry, cx - rx, cy,
                    cx - rx, cy - k * ry, cx - k * rx, cy - ry, cx, cy - ry,
                    cx + k * rx, cy - ry, cx + rx, cy - k * ry, cx + rx, cy,
                };
                StringBuilder path = new StringBuilder();
                path.Append(F(v[0], 2) + " " + F(v[1], 2) + " m");
                for (int curve = 0; curve < 4; curve++)
                {
                    for (int i = 0; i < 6; i++)
                    {
                        path.Append(" " + F(v[2 + curve * 6 + i], 2));
                    }
                    path.Append(" c");
                }
                Ops.Add(path + " S");
            }

            public void Rect(double x, double y, double w, double h, double[] rgb, double width, bool dash)
            {
                Colour(rgb);
                Pen(width, dash);
                Ops.Add(F(x, 2) + " " + F(Y(y + h), 2) + " " + F(w, 2) + " " + F(h, 2) + " re S");
            }

            public void Text(double x, double y, string value, double size, bool bold, double[] rgb)
            {
                Colour(rgb, false);
                Ops.Add("BT /" + (bold ? "F2" : "F1") + " " + F(size, 2) + " Tf " + F(x, 2) + " " + F(Y(y), 2) +
                    " Td (" + PdfString(value) + ") Tj ET");
            }
        }
    }

    /// <summary>
    /// Writes the tree PDF next to the robot file at the end of an export (issue 299): &lt;robot&gt;_tree.pdf in
    /// the urdf folder. A failure is logged and never fails the export.
    /// </summary>
    public static class UrdfTreeExport
    {
        private static readonly log4net.ILog logger = SW2URDF.Utilities.Logger.GetLogger();
        public const string Suffix = "_tree.pdf";

        /// <summary>"demo.urdf" or "demo.xacro" gives "demo_tree.pdf" in the same folder.</summary>
        public static string PdfPath(string robotFilePath)
        {
            string directory = Path.GetDirectoryName(robotFilePath) ?? "";
            return Path.Combine(directory, Path.GetFileNameWithoutExtension(robotFilePath) + Suffix);
        }

        /// <summary>
        /// Writes the tree PDF of the robot file just written. With the xacro macro layout the plain URDF content
        /// before the macro wrapping is drawn (plainUrdf), otherwise the file itself is read. Returns the path of
        /// the PDF, or null when it could not be written (the reason is logged).
        /// </summary>
        public static string TryWrite(string robotFilePath, Func<System.Xml.Linq.XElement> plainUrdf = null)
        {
            string pdfPath = null;
            try
            {
                pdfPath = PdfPath(robotFilePath);
                System.Xml.Linq.XElement root = plainUrdf != null
                    ? plainUrdf()
                    : System.Xml.Linq.XElement.Load(robotFilePath);
                UrdfTree robot = UrdfTree.FromElement(root, robotFilePath);
                List<UrdfTreeFinding> findings = UrdfTreePdf.Write(robot, pdfPath);
                logger.Info("Wrote the URDF tree to " + pdfPath + ": " +
                    findings.Count(f => f.Level == UrdfTreeFinding.Error) + " errors, " +
                    findings.Count(f => f.Level == UrdfTreeFinding.Warning) + " warnings");
                foreach (UrdfTreeFinding finding in findings)
                {
                    logger.Warn("URDF tree " + finding);
                }
                return pdfPath;
            }
            catch (Exception e)
            {
                logger.Error("Writing the URDF tree PDF " + (pdfPath ?? robotFilePath) + " failed; the export goes on", e);
                return null;
            }
        }

        /// <summary>Writes the tree PDF of a robot the exporter just wrote to robotFilePath.</summary>
        public static string TryWrite(SW2URDF.URDF.Robot robot, string robotFilePath, bool xacro)
        {
            if (!xacro)
            {
                return TryWrite(robotFilePath);
            }
            return TryWrite(robotFilePath, () =>
                System.Xml.Linq.XElement.Parse(XacroMacro.PlainDocument(robot).OuterXml));
        }
    }
}
