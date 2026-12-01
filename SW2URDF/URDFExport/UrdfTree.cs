using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Xml.Linq;

namespace SW2URDF.URDFExport
{
    /// <summary>
    /// One problem of a URDF tree (issue 299): level (error / warning), the link, joint or robot it belongs to, a
    /// message code and the message. The same findings as scripts/urdf_tree.py.
    /// </summary>
    public class UrdfTreeFinding
    {
        public const string Error = "error";
        public const string Warning = "warning";

        public string Level { get; }
        public string Kind { get; }
        public string Name { get; }
        public string Code { get; }
        public string Message { get; }

        public UrdfTreeFinding(string level, string kind, string name, string code, string message)
        {
            Level = level;
            Kind = kind;
            Name = name ?? "";
            Code = code;
            Message = message;
        }

        /// <summary>"joint arm_joint", or the kind alone when there is no name.</summary>
        public string Target()
        {
            return Name.Length > 0 ? Kind + " " + Name : Kind;
        }

        public override string ToString()
        {
            return Level + ": " + Target() + ": " + Message;
        }
    }

    /// <summary>One joint of a URDF: name, type, parent and child link (null when the tag or attribute is missing).</summary>
    public class UrdfTreeJoint
    {
        public XElement Element { get; }
        public string Name { get; }
        public string Type { get; }
        public string Parent { get; }
        public string Child { get; }

        public UrdfTreeJoint(XElement element)
        {
            Element = element;
            Name = (string)element.Attribute("name") ?? "";
            Type = (string)element.Attribute("type") ?? "";
            XElement parent = element.Element("parent");
            XElement child = element.Element("child");
            Parent = parent == null ? null : (string)parent.Attribute("link");
            Child = child == null ? null : (string)child.Attribute("link");
        }
    }

    /// <summary>A map that keeps the order its keys were added in, like a Python dict.</summary>
    public class UrdfTreeJointMap
    {
        private readonly Dictionary<string, List<UrdfTreeJoint>> map = new Dictionary<string, List<UrdfTreeJoint>>();
        public List<string> Keys { get; } = new List<string>();

        public void Add(string key, UrdfTreeJoint joint)
        {
            if (!map.ContainsKey(key))
            {
                Keys.Add(key);
            }
            if (!map.TryGetValue(key, out List<UrdfTreeJoint> list))
        {
            list = new List<UrdfTreeJoint>();
            map[key] = list;
        }
        list.Add(joint);
        }

        public bool Contains(string key)
        {
            return map.ContainsKey(key);
        }

        public List<UrdfTreeJoint> Get(string key)
        {
            return map.TryGetValue(key, out List<UrdfTreeJoint> list) ? list : null;
        }
    }

    /// <summary>
    /// The links and joints of one &lt;robot&gt;, in file order, plus where the file is (to find meshes).
    /// A port of the model and the checks of scripts/urdf_tree.py; the findings and their messages are the same.
    /// </summary>
    public class UrdfTree
    {
        private static readonly string[] JointTypes = { "revolute", "continuous", "prismatic", "fixed", "floating", "planar" };
        private static readonly string[] Moving = { "revolute", "continuous", "prismatic", "planar" };
        private static readonly string[] NeedsLimit = { "revolute", "prismatic" };
        private const double Tolerance = 1e-9;

        public string Path { get; }
        public string Name { get; }
        public List<XElement> Links { get; }
        public List<UrdfTreeJoint> Joints { get; }
        public List<string> LinkNames { get; }
        public Dictionary<string, XElement> LinkByName { get; } = new Dictionary<string, XElement>();
        public Dictionary<string, UrdfTreeJoint> JointByName { get; } = new Dictionary<string, UrdfTreeJoint>();

        public UrdfTree(XElement robot, string path)
        {
            Path = path;
            Name = (string)robot.Attribute("name") ?? "";
            Links = robot.Elements("link").ToList();
            Joints = robot.Elements("joint").Select(j => new UrdfTreeJoint(j)).ToList();
            LinkNames = Links.Select(l => (string)l.Attribute("name") ?? "").ToList();
            for (int i = 0; i < Links.Count; i++)
            {
                if (!LinkByName.ContainsKey(LinkNames[i]))
                {
                    LinkByName[LinkNames[i]] = Links[i];
                }
            }
            foreach (UrdfTreeJoint joint in Joints)
            {
                if (!JointByName.ContainsKey(joint.Name))
                {
                    JointByName[joint.Name] = joint;
                }
            }
        }

        /// <summary>Reads a URDF file. Throws when it cannot be read or its root is not &lt;robot&gt;.</summary>
        public static UrdfTree Load(string path)
        {
            XElement root = XElement.Load(path);
            return FromElement(root, path);
        }

        public static UrdfTree FromElement(XElement root, string path)
        {
            if (root.Name.LocalName != "robot" || root.Name.Namespace != XNamespace.None)
            {
                throw new InvalidDataException("the root element is <" + root.Name.LocalName + ">, not <robot>");
            }
            return new UrdfTree(root, path);
        }

        /// <summary>parent link name -> joints whose parent it is, in file order (both links exist).</summary>
        public Dictionary<string, List<UrdfTreeJoint>> Children()
        {
            Dictionary<string, List<UrdfTreeJoint>> result = new Dictionary<string, List<UrdfTreeJoint>>();
            foreach (UrdfTreeJoint joint in Joints)
            {
                if (joint.Parent != null && joint.Child != null &&
                    LinkByName.ContainsKey(joint.Parent) && LinkByName.ContainsKey(joint.Child))
                {
                    Append(result, joint.Parent, joint);
                }
            }
            return result;
        }

        /// <summary>child link name -> joints whose child it is, in the order the child names first appear.</summary>
        public UrdfTreeJointMap ParentJoints()
        {
            UrdfTreeJointMap result = new UrdfTreeJointMap();
            foreach (UrdfTreeJoint joint in Joints)
            {
                if (joint.Child != null)
                {
                    result.Add(joint.Child, joint);
                }
            }
            return result;
        }

        public List<string> Roots()
        {
            UrdfTreeJointMap parents = ParentJoints();
            return LinkNames.Where(name => name.Length > 0 && !parents.Contains(name)).ToList();
        }

        private static void Append(Dictionary<string, List<UrdfTreeJoint>> map, string key, UrdfTreeJoint joint)
        {
            if (!map.TryGetValue(key, out List<UrdfTreeJoint> list))
            {
                list = new List<UrdfTreeJoint>();
                map[key] = list;
            }
            list.Add(joint);
        }

        // ------------------------------------------------------------------------------------------ numbers

        /// <summary>'1 2 3' gives [1, 2, 3]; null when it is not exactly count finite numbers.</summary>
        public static double[] Numbers(string text, int count)
        {
            string[] parts = (text ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != count)
            {
                return null;
            }
            double[] values = new double[count];
            for (int i = 0; i < count; i++)
            {
                if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) ||
                    double.IsNaN(values[i]) || double.IsInfinity(values[i]))
                {
                    return null;
                }
            }
            return values;
        }

        public static double? Number(string text)
        {
            double[] values = Numbers(text, 1);
            return values == null ? (double?)null : values[0];
        }

        /// <summary>Eigenvalues of a symmetric 3x3 matrix (closed form), ascending.</summary>
        public static double[] PrincipalMoments(double[,] m)
        {
            double p1 = m[0, 1] * m[0, 1] + m[0, 2] * m[0, 2] + m[1, 2] * m[1, 2];
            double q = (m[0, 0] + m[1, 1] + m[2, 2]) / 3.0;
            double[] result;
            if (p1 == 0)
            {
                result = new[] { m[0, 0], m[1, 1], m[2, 2] };
            }
            else
            {
                double p2 = (m[0, 0] - q) * (m[0, 0] - q) + (m[1, 1] - q) * (m[1, 1] - q) +
                    (m[2, 2] - q) * (m[2, 2] - q) + 2 * p1;
                double p = Math.Sqrt(p2 / 6.0);
                double[,] b = new double[3, 3];
                for (int i = 0; i < 3; i++)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        b[i, j] = (m[i, j] - (i == j ? q : 0.0)) / p;
                    }
                }
                double det = b[0, 0] * (b[1, 1] * b[2, 2] - b[1, 2] * b[2, 1])
                    - b[0, 1] * (b[1, 0] * b[2, 2] - b[1, 2] * b[2, 0])
                    + b[0, 2] * (b[1, 0] * b[2, 1] - b[1, 1] * b[2, 0]);
                double r = Math.Max(-1.0, Math.Min(1.0, det / 2.0));
                double phi = Math.Acos(r) / 3.0;
                double e1 = q + 2 * p * Math.Cos(phi);
                double e3 = q + 2 * p * Math.Cos(phi + 2 * Math.PI / 3);
                result = new[] { e1, 3 * q - e1 - e3, e3 };
            }
            Array.Sort(result);
            return result;
        }

        // ------------------------------------------------------------------------------------------ formatting

        /// <summary>The value as C printf "%g" (and Python "%g") writes it: 6 significant digits.</summary>
        public static string FormatG(double value)
        {
            if (double.IsNaN(value))
            {
                return "nan";
            }
            if (double.IsInfinity(value))
            {
                return value > 0 ? "inf" : "-inf";
            }
            bool negative = value < 0 || (value == 0 && BitConverter.DoubleToInt64Bits(value) < 0);
            if (value == 0)
            {
                return negative ? "-0" : "0";
            }
            Fraction(Math.Abs(value), out BigInteger numerator, out BigInteger denominator);
            int exponent = DecimalExponent(numerator, denominator);
            BigInteger digits = RoundHalfEven(numerator * Pow10(5 - exponent), denominator, 5 - exponent);
            if (digits >= 1000000)
            {
                digits /= 10;
                exponent++;
            }
            string text = digits.ToString(CultureInfo.InvariantCulture);
            string sign = negative ? "-" : "";
            if (exponent >= -4 && exponent < 6)
            {
                string fixedText;
                if (exponent >= 5)
                {
                    fixedText = text;
                }
                else if (exponent >= 0)
                {
                    fixedText = text.Substring(0, exponent + 1) + "." + text.Substring(exponent + 1);
                }
                else
                {
                    fixedText = "0." + new string('0', -exponent - 1) + text;
                }
                return sign + StripZeros(fixedText);
            }
            string mantissa = StripZeros(text.Substring(0, 1) + "." + text.Substring(1));
            int absolute = Math.Abs(exponent);
            return sign + mantissa + "e" + (exponent < 0 ? "-" : "+") +
                (absolute < 10 ? "0" : "") + absolute.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The value as C printf "%.Nf" writes it, rounded exactly (half to even on the binary value).</summary>
        public static string FormatFixed(double value, int decimals)
        {
            bool negative = value < 0 || (value == 0 && BitConverter.DoubleToInt64Bits(value) < 0);
            BigInteger scaled = 0;
            if (value != 0)
            {
                Fraction(Math.Abs(value), out BigInteger numerator, out BigInteger denominator);
                scaled = RoundHalfEven(numerator * Pow10(decimals), denominator, decimals);
            }
            string text = scaled.ToString(CultureInfo.InvariantCulture).PadLeft(decimals + 1, '0');
            string result = decimals > 0
                ? text.Substring(0, text.Length - decimals) + "." + text.Substring(text.Length - decimals)
                : text;
            return (negative ? "-" : "") + result;
        }

        private static string StripZeros(string text)
        {
            if (text.IndexOf('.') < 0)
            {
                return text;
            }
            return text.TrimEnd('0').TrimEnd('.');
        }

        private static void Fraction(double value, out BigInteger numerator, out BigInteger denominator)
        {
            long bits = BitConverter.DoubleToInt64Bits(value);
            int rawExponent = (int)((bits >> 52) & 0x7FF);
            long mantissa = bits & 0xFFFFFFFFFFFFFL;
            int exponent;
            if (rawExponent == 0)
            {
                exponent = -1074;
            }
            else
            {
                mantissa |= 1L << 52;
                exponent = rawExponent - 1075;
            }
            if (exponent >= 0)
            {
                numerator = new BigInteger(mantissa) << exponent;
                denominator = BigInteger.One;
            }
            else
            {
                numerator = new BigInteger(mantissa);
                denominator = BigInteger.One << -exponent;
            }
        }

        private static BigInteger Pow10(int exponent)
        {
            return exponent >= 0 ? BigInteger.Pow(10, exponent) : BigInteger.One;
        }

        /// <summary>numerator * 10^scale / denominator rounded half to even, where numerator already holds 10^scale
        /// when scale is positive; for a negative scale the denominator is multiplied instead.</summary>
        private static BigInteger RoundHalfEven(BigInteger numerator, BigInteger denominator, int scale)
        {
            if (scale < 0)
            {
                denominator *= BigInteger.Pow(10, -scale);
            }
            BigInteger quotient = BigInteger.DivRem(numerator, denominator, out BigInteger remainder);
            int compare = (remainder * 2).CompareTo(denominator);
            if (compare > 0 || (compare == 0 && !quotient.IsEven))
            {
                quotient += 1;
            }
            return quotient;
        }

        /// <summary>floor(log10(numerator / denominator)) for a positive fraction.</summary>
        private static int DecimalExponent(BigInteger numerator, BigInteger denominator)
        {
            int exponent = (int)Math.Floor(BigInteger.Log10(numerator) - BigInteger.Log10(denominator));
            while (Compare(numerator, denominator, exponent) < 0)
            {
                exponent--;
            }
            while (Compare(numerator, denominator, exponent + 1) >= 0)
            {
                exponent++;
            }
            return exponent;
        }

        /// <summary>Compares numerator / denominator with 10^exponent.</summary>
        private static int Compare(BigInteger numerator, BigInteger denominator, int exponent)
        {
            return exponent >= 0
                ? numerator.CompareTo(denominator * BigInteger.Pow(10, exponent))
                : (numerator * BigInteger.Pow(10, -exponent)).CompareTo(denominator);
        }

        // ------------------------------------------------------------------------------------------ meshes

        /// <summary>The file a mesh filename points to; null when a package:// package is not found.</summary>
        public static string ResolveMesh(string filename, string urdfPath, out string package)
        {
            package = null;
            string start = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(urdfPath));
            if (filename.StartsWith("package://", StringComparison.Ordinal))
            {
                string rest = filename.Substring("package://".Length);
                int slash = rest.IndexOf('/');
                package = slash < 0 ? rest : rest.Substring(0, slash);
                string relative = slash < 0 ? "" : rest.Substring(slash + 1);
                string folder = start;
                while (true)
                {
                    if (System.IO.Path.GetFileName(folder) == package)
                    {
                        return Normalize(System.IO.Path.Combine(folder, relative));
                    }
                    string candidate = System.IO.Path.Combine(folder, package);
                    if (Directory.Exists(candidate))
                    {
                        return Normalize(System.IO.Path.Combine(candidate, relative));
                    }
                    string up = System.IO.Path.GetDirectoryName(folder);
                    if (string.IsNullOrEmpty(up) || up == folder)
                    {
                        break;
                    }
                    folder = up;
                }
                string packagePath = Environment.GetEnvironmentVariable("ROS_PACKAGE_PATH") ?? "";
                foreach (string root in packagePath.Split(System.IO.Path.PathSeparator))
                {
                    if (root.Length > 0 && Directory.Exists(System.IO.Path.Combine(root, package)))
                    {
                        return Normalize(System.IO.Path.Combine(root, package, relative));
                    }
                }
                return null;
            }
            if (filename.StartsWith("file://", StringComparison.Ordinal))
            {
                return Normalize(filename.Substring("file://".Length));
            }
            return Normalize(System.IO.Path.Combine(start, filename));
        }

        /// <summary>Like Python os.path.normpath on Windows: forward slashes become backslashes, "." and ".." go.</summary>
        private static string Normalize(string path)
        {
            try
            {
                return System.IO.Path.GetFullPath(path.Replace('/', '\\'));
            }
            catch (Exception)
            {
                return path.Replace('/', '\\');
            }
        }

        /// <summary>(part, filename) of every visual / collision mesh of a link; a file used by both is listed once.</summary>
        public static List<KeyValuePair<string, string>> Meshes(XElement link)
        {
            List<string> order = new List<string>();
            Dictionary<string, List<string>> parts = new Dictionary<string, List<string>>();
            foreach (string part in new[] { "visual", "collision" })
            {
                foreach (XElement element in link.Elements(part))
                {
                    XElement geometry = element.Element("geometry");
                    XElement mesh = geometry?.Element("mesh");
                    string filename = mesh == null ? null : (string)mesh.Attribute("filename");
                    if (string.IsNullOrEmpty(filename))
                    {
                        continue;
                    }
                    if (!parts.TryGetValue(filename, out List<string> names))
                    {
                        names = new List<string>();
                        parts[filename] = names;
                        order.Add(filename);
                    }
                    if (!names.Contains(part))
                    {
                        names.Add(part);
                    }
                }
            }
            return order.Select(f => new KeyValuePair<string, string>(string.Join("/", parts[f]), f)).ToList();
        }

        // ------------------------------------------------------------------------------------------ checks

        /// <summary>The findings for the robot, errors and warnings, in the order of scripts/urdf_tree.py.</summary>
        public List<UrdfTreeFinding> Check(bool checkMeshes = true)
        {
            List<UrdfTreeFinding> findings = new List<UrdfTreeFinding>();
            void Add(string level, string kind, string name, string code, string message)
            {
                findings.Add(new UrdfTreeFinding(level, kind, name, code, message));
            }

            foreach (var group in new[]
            {
                new { Kind = "link", Names = LinkNames, Code = "duplicate_link" },
                new { Kind = "joint", Names = Joints.Select(j => j.Name).ToList(), Code = "duplicate_joint" },
            })
            {
                Dictionary<string, int> seen = new Dictionary<string, int>();
                foreach (string name in group.Names)
                {
                    if (name.Length == 0)
                    {
                        Add(UrdfTreeFinding.Error, group.Kind, "", "empty_name", "a " + group.Kind + " has no name");
                    }
                    seen[name] = (seen.TryGetValue(name, out int count) ? count : 0) + 1;
                }
                foreach (string name in group.Names)
                {
                    if (name.Length > 0 && seen.TryGetValue(name, out int count) && count > 1)
                    {
                        Add(UrdfTreeFinding.Error, group.Kind, name, group.Code,
                            group.Kind + " name \"" + name + "\" is used " + count + " times");
                        seen[name] = 0;
                    }
                }
            }

            foreach (UrdfTreeJoint joint in Joints)
            {
                CheckJoint(joint, Add);
            }
            foreach (XElement link in Links)
            {
                CheckLink(link, Add, checkMeshes);
            }
            CheckTree(Add);
            return findings;
        }

        private delegate void AddFinding(string level, string kind, string name, string code, string message);

        private static string BadNumber(string where, string text, int count)
        {
            return where + ": \"" + text + "\" is not " + count + " numbers";
        }

        private void CheckJoint(UrdfTreeJoint joint, AddFinding add)
        {
            string name = joint.Name;
            const string E = UrdfTreeFinding.Error, W = UrdfTreeFinding.Warning;
            if (!JointTypes.Contains(joint.Type))
            {
                add(E, "joint", name, "unknown_type",
                    "joint type \"" + joint.Type + "\" is not one of " + string.Join(", ", JointTypes));
            }
            foreach (var role in new[]
            {
                new { Role = "parent", Value = joint.Parent, Code = "missing_parent_tag" },
                new { Role = "child", Value = joint.Child, Code = "missing_child_tag" },
            })
            {
                if (role.Value == null)
                {
                    add(E, "joint", name, role.Code, "joint has no <" + role.Role + " link=...>");
                }
                else if (!LinkByName.ContainsKey(role.Value))
                {
                    add(E, "joint", name, "missing_link", role.Role + " link \"" + role.Value + "\" does not exist");
                }
            }
            if (joint.Parent != null && joint.Parent == joint.Child)
            {
                add(E, "joint", name, "self_joint", "parent and child are the same link \"" + joint.Parent + "\"");
            }

            XElement origin = joint.Element.Element("origin");
            if (origin != null)
            {
                foreach (string attribute in new[] { "xyz", "rpy" })
                {
                    string text = (string)origin.Attribute(attribute);
                    if (text != null && Numbers(text, 3) == null)
                    {
                        add(E, "joint", name, "bad_number", BadNumber("origin " + attribute, text, 3));
                    }
                }
            }

            if (Moving.Contains(joint.Type))
            {
                XElement axis = joint.Element.Element("axis");
                if (axis == null)
                {
                    add(W, "joint", name, "default_axis", "moving joint has no <axis>; it turns about / slides along x (1 0 0)");
                }
                else
                {
                    string text = (string)axis.Attribute("xyz");
                    double[] values = Numbers(text, 3);
                    if (values == null)
                    {
                        add(E, "joint", name, "bad_number", BadNumber("axis xyz", text ?? "", 3));
                    }
                    else
                    {
                        double length = Math.Sqrt(values.Sum(v => v * v));
                        if (length < Tolerance)
                        {
                            add(E, "joint", name, "zero_axis", "axis is zero");
                        }
                        else if (Math.Abs(length - 1.0) > 1e-6)
                        {
                            add(W, "joint", name, "axis_not_unit", "axis length is " + FormatG(length) + ", not 1");
                        }
                    }
                }
            }

            XElement limit = joint.Element.Element("limit");
            if (NeedsLimit.Contains(joint.Type) && limit == null)
            {
                add(E, "joint", name, "missing_limit", joint.Type + " joint has no <limit>");
            }
            if (limit != null && Moving.Contains(joint.Type))
            {
                Dictionary<string, double> values = new Dictionary<string, double>();
                foreach (string attribute in new[] { "lower", "upper", "effort", "velocity" })
                {
                    string text = (string)limit.Attribute(attribute);
                    if (text == null)
                    {
                        if (attribute == "effort" || attribute == "velocity")
                        {
                            add(E, "joint", name, "limit_attr", "<limit> has no " + attribute + " (required)");
                        }
                        continue;
                    }
                    double? value = Number(text);
                    if (value == null)
                    {
                        add(E, "joint", name, "bad_number", BadNumber("limit " + attribute, text, 1));
                    }
                    else
                    {
                        values[attribute] = value.Value;
                    }
                }
                if (NeedsLimit.Contains(joint.Type))
                {
                    double lower = values.TryGetValue("lower", out double l) ? l : 0.0;
                    double upper = values.TryGetValue("upper", out double u) ? u : 0.0;
                    if (lower > upper)
                    {
                        add(E, "joint", name, "limit_order",
                            "limit lower " + FormatG(lower) + " is greater than upper " + FormatG(upper));
                    }
                    else if (lower == upper)
                    {
                        add(W, "joint", name, "limit_zero_range",
                            "limit lower = upper = " + FormatG(lower) + ": the joint cannot move");
                    }
                }
                foreach (string attribute in new[] { "effort", "velocity" })
                {
                    if (values.TryGetValue(attribute, out double value) && value == 0.0)
                    {
                        add(W, "joint", name, "limit_zero", "limit " + attribute + " is 0");
                    }
                }
            }

            XElement mimic = joint.Element.Element("mimic");
            if (mimic != null)
            {
                string target = (string)mimic.Attribute("joint");
                if (target == null || !JointByName.ContainsKey(target))
                {
                    add(E, "joint", name, "mimic_missing", "mimic joint \"" + (target ?? "") + "\" does not exist");
                }
            }
        }

        private void CheckLink(XElement link, AddFinding add, bool checkMeshes)
        {
            string name = (string)link.Attribute("name") ?? "";
            const string E = UrdfTreeFinding.Error, W = UrdfTreeFinding.Warning;
            XElement inertial = link.Element("inertial");
            if (inertial == null)
            {
                // A link without geometry is a frame (sensor mount, slot, tool point) and needs no mass.
                if (link.Element("visual") != null || link.Element("collision") != null)
                {
                    add(W, "link", name, "no_inertial", "link has visual or collision geometry but no <inertial> (no mass)");
                }
            }
            else
            {
                XElement mass = inertial.Element("mass");
                string massText = mass == null ? null : (string)mass.Attribute("value");
                if (massText == null)
                {
                    add(E, "link", name, "no_mass", "<inertial> has no <mass value=...>");
                }
                else
                {
                    double? value = Number(massText);
                    if (value == null)
                    {
                        add(E, "link", name, "bad_number", BadNumber("mass", massText, 1));
                    }
                    else if (value.Value <= 0)
                    {
                        add(E, "link", name, "bad_mass", "mass " + FormatG(value.Value) + " is not greater than 0");
                    }
                }
                XElement inertia = inertial.Element("inertia");
                if (inertia == null)
                {
                    add(E, "link", name, "inertia_missing", "<inertial> has no <inertia>");
                }
                else
                {
                    string[] keys = { "ixx", "ixy", "ixz", "iyy", "iyz", "izz" };
                    Dictionary<string, double?> values = new Dictionary<string, double?>();
                    foreach (string key in keys)
                    {
                        string text = (string)inertia.Attribute(key);
                        double? value = Number(text);
                        if (value == null)
                        {
                            add(E, "link", name, "bad_number", BadNumber("inertia " + key, text ?? "", 1));
                        }
                        values[key] = value;
                    }
                    if (keys.All(k => values[k] != null))
                    {
                        double[,] matrix =
                        {
                            { values["ixx"].Value, values["ixy"].Value, values["ixz"].Value },
                            { values["ixy"].Value, values["iyy"].Value, values["iyz"].Value },
                            { values["ixz"].Value, values["iyz"].Value, values["izz"].Value },
                        };
                        double[] moments = PrincipalMoments(matrix);
                        double scale = moments.Max(m => Math.Abs(m));
                        if (scale == 0)
                        {
                            scale = 1.0;
                        }
                        if (moments[0] <= Tolerance * scale)
                        {
                            add(E, "link", name, "inertia_not_pd", "inertia matrix is not positive definite");
                        }
                        else if (moments[0] + moments[1] < moments[2] * (1 - 1e-6))
                        {
                            add(W, "link", name, "inertia_triangle", "principal inertias " + FormatG(moments[0]) + ", " +
                                FormatG(moments[1]) + ", " + FormatG(moments[2]) + " break the triangle inequality");
                        }
                    }
                }
            }

            if (checkMeshes)
            {
                foreach (KeyValuePair<string, string> mesh in Meshes(link))
                {
                    string path = ResolveMesh(mesh.Value, Path, out string package);
                    if (path == null)
                    {
                        add(E, "link", name, "mesh_unresolved", mesh.Key + " mesh \"" + mesh.Value + "\": package \"" +
                            package + "\" not found next to the file");
                    }
                    else if (!File.Exists(path))
                    {
                        add(E, "link", name, "mesh_missing", mesh.Key + " mesh \"" + mesh.Value + "\" not found (looked at " +
                            path + ")");
                    }
                }
            }
        }

        private void CheckTree(AddFinding add)
        {
            const string E = UrdfTreeFinding.Error;
            UrdfTreeJointMap parents = ParentJoints();
            foreach (string link in parents.Keys)
            {
                List<UrdfTreeJoint> joints = parents.Get(link);
                if (LinkByName.ContainsKey(link) && joints.Count > 1)
                {
                    add(E, "link", link, "two_parents", "link \"" + link + "\" is the child of " + joints.Count +
                        " joints: " + string.Join(", ", joints.Select(j => j.Name)));
                }
            }
            List<string> roots = Roots();
            if (Links.Count > 0 && roots.Count == 0)
            {
                add(E, "robot", Name, "no_root", "no root link: every link is the child of a joint (the joints form a cycle)");
            }
            else if (roots.Count > 1)
            {
                add(E, "robot", Name, "many_roots", roots.Count + " root links (" + string.Join(", ", roots) +
                    "); a robot has exactly one");
            }
            HashSet<string> reached = Reachable();
            List<string> inCycle = LinkNames.Where(n => n.Length > 0 && !reached.Contains(n) && !Detached(n)).ToList();
            if (roots.Count > 0 && inCycle.Count > 0)
            {
                add(E, "robot", Name, "cycle", "links " + string.Join(", ", inCycle) +
                    " form a cycle and cannot be reached from the root");
            }
        }

        /// <summary>True when a link hangs below a joint whose parent link does not exist (already reported).</summary>
        private bool Detached(string name)
        {
            UrdfTreeJointMap parents = ParentJoints();
            HashSet<string> seen = new HashSet<string>();
            while (seen.Add(name))
            {
                List<UrdfTreeJoint> joints = parents.Get(name);
                if (joints == null || joints.Count == 0)
                {
                    return false;
                }
                string parent = joints[0].Parent;
                if (parent == null || !LinkByName.ContainsKey(parent))
                {
                    return true;
                }
                name = parent;
            }
            return false;
        }

        public HashSet<string> Reachable()
        {
            Dictionary<string, List<UrdfTreeJoint>> children = Children();
            HashSet<string> seen = new HashSet<string>();
            Stack<string> stack = new Stack<string>(Roots());
            while (stack.Count > 0)
            {
                string name = stack.Pop();
                if (!seen.Add(name))
                {
                    continue;
                }
                if (children.TryGetValue(name, out List<UrdfTreeJoint> joints))
                {
                    foreach (UrdfTreeJoint joint in joints)
                    {
                        stack.Push(joint.Child);
                    }
                }
            }
            return seen;
        }

        /// <summary>The text of a finding list, one line per finding: "level: target: message".</summary>
        public static string Describe(IEnumerable<UrdfTreeFinding> findings)
        {
            StringBuilder text = new StringBuilder();
            foreach (UrdfTreeFinding finding in findings)
            {
                text.AppendLine(finding.ToString());
            }
            return text.ToString();
        }
    }
}
