using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using SW2URDF.URDF;
using SW2URDF.URDFExport;
using Xunit;

namespace SW2URDF.Test
{
    /// <summary>
    /// The URDF tree check and PDF of the add-in (issue 299), a port of scripts/urdf_tree.py. The reference
    /// SW2URDF/Test/UrdfTree/reference.tsv is written by scripts/make_urdf_tree_reference.py from the Python script
    /// for every committed examples/**/urdf/*.urdf and the crafted cases next to it. Does not need SolidWorks.
    /// </summary>
    public class TestUrdfTree
    {
        private static string RepositoryDirectory()
        {
            return Path.GetDirectoryName(Path.GetFullPath(SW2URDFTest.GetExamplesDirectory()));
        }

        private static string CasesDirectory()
        {
            return Path.Combine(RepositoryDirectory(), "SW2URDF", "Test", "UrdfTree");
        }

        private static string HideRepository(string text, string repository)
        {
            return text.Replace(repository, "<repo>").Replace('\\', '/');
        }

        private static string Hex(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return string.Concat(sha.ComputeHash(data).Select(b => b.ToString("x2")));
            }
        }

        /// <summary>The lines the C# port gives for one input, in the format of the reference.</summary>
        private static List<string> Describe(string relative, string repository, out string pdfHash, out bool hidden)
        {
            string path = Path.Combine(repository, relative.Replace('/', Path.DirectorySeparatorChar));
            UrdfTree robot = UrdfTree.Load(path);
            List<UrdfTreeFinding> findings = robot.Check();
            List<string> lines = new List<string> { "case\t" + relative };
            hidden = false;
            foreach (UrdfTreeFinding f in findings)
            {
                string message = HideRepository(f.Message, repository);
                hidden |= message != f.Message;
                lines.Add(string.Join("\t", "finding", f.Level, f.Kind, f.Name, f.Code, message));
            }
            foreach (UrdfTreeNode node in UrdfTreePdf.LayOut(robot, findings).Nodes)
            {
                lines.Add(string.Join("\t", "node", node.Depth.ToString(), node.Kind, node.Name,
                    UrdfTree.FormatFixed(node.X, 2), string.Join(" | ", node.Label)));
            }
            pdfHash = Hex(UrdfTreePdf.Build(robot, findings));
            return lines;
        }

        private static List<List<string>> ReferenceCases()
        {
            string[] lines = File.ReadAllText(Path.Combine(CasesDirectory(), "reference.tsv"), Encoding.UTF8)
                .Replace("\r\n", "\n").Split('\n');
            List<List<string>> cases = new List<List<string>>();
            foreach (string line in lines)
            {
                if (line.Length == 0)
                {
                    continue;
                }
                if (line.StartsWith("case\t", StringComparison.Ordinal))
                {
                    cases.Add(new List<string>());
                }
                cases[cases.Count - 1].Add(line);
            }
            return cases;
        }

        [Fact]
        public void TheReferenceCoversEveryExampleAndEveryFindingCode()
        {
            List<List<string>> cases = ReferenceCases();
            string repository = RepositoryDirectory();
            List<string> examples = Directory.GetFiles(Path.Combine(repository, "examples"), "*.urdf", SearchOption.AllDirectories)
                .Where(p => Path.GetFileName(Path.GetDirectoryName(p)) == "urdf")
                .Select(p => p.Substring(repository.Length + 1).Replace('\\', '/'))
                .ToList();
            List<string> named = cases.Select(c => c[0].Substring("case\t".Length)).ToList();
            Assert.NotEmpty(examples);
            Assert.Empty(examples.Except(named));
            string[] codes =
            {
                "empty_name", "duplicate_link", "duplicate_joint", "unknown_type", "missing_parent_tag",
                "missing_child_tag", "missing_link", "self_joint", "two_parents", "no_root", "many_roots", "cycle",
                "bad_number", "zero_axis", "axis_not_unit", "default_axis", "missing_limit", "limit_attr", "limit_order",
                "limit_zero_range", "limit_zero", "mimic_missing", "no_inertial", "bad_mass", "no_mass",
                "inertia_missing", "inertia_not_pd", "inertia_triangle", "mesh_missing", "mesh_unresolved",
            };
            HashSet<string> found = new HashSet<string>(cases.SelectMany(c => c)
                .Where(l => l.StartsWith("finding\t", StringComparison.Ordinal)).Select(l => l.Split('\t')[4]));
            Assert.Empty(codes.Where(c => !found.Contains(c)));
        }

        [Fact]
        public void FindingsLabelsLayoutAndPdfAreThoseOfThePythonScript()
        {
            string repository = RepositoryDirectory();
            List<string> differences = new List<string>();
            int pdfs = 0;
            foreach (List<string> reference in ReferenceCases())
            {
                string relative = reference[0].Substring("case\t".Length);
                List<string> actual = Describe(relative, repository, out string hash, out bool hidden);
                string expectedHash = reference[reference.Count - 1].Substring("pdf\t".Length);
                List<string> expected = reference.Take(reference.Count - 1).ToList();
                for (int i = 0; i < Math.Max(expected.Count, actual.Count); i++)
                {
                    string e = i < expected.Count ? expected[i] : "(none)";
                    string a = i < actual.Count ? actual[i] : "(none)";
                    if (e != a)
                    {
                        differences.Add(relative + " line " + i + ": expected [" + e + "] got [" + a + "]");
                        break;
                    }
                }
                Assert.Equal(expectedHash == "-", hidden);
                if (expectedHash != "-")
                {
                    pdfs++;
                    if (expectedHash != hash)
                    {
                        differences.Add(relative + ": the PDF differs from the one of urdf_tree.py");
                    }
                }
            }
            Assert.True(differences.Count == 0, string.Join("\n", differences));
            Assert.True(pdfs >= 9, pdfs + " PDFs compared");
        }

        [Fact]
        public void NumbersArePrintedLikePrintfG()
        {
            object[,] cases =
            {
                { 0.0, "0" },
                { -0.0, "-0" },
                { 1.0, "1" },
                { 0.0219998, "0.0219998" },
                { -0.005, "-0.005" },
                { 1.5707963267949, "1.5708" },
                { 3.14159265358979, "3.14159" },
                { 1e-7, "1e-07" },
                { 0.0001, "0.0001" },
                { 0.000123456, "0.000123456" },
                { 123456789.0, "1.23457e+08" },
                { 999999.5, "1e+06" },
                { 100000.0, "100000" },
                { 2.5e-300, "2.5e-300" },
                { 0.5, "0.5" },
            };
            for (int i = 0; i < cases.GetLength(0); i++)
            {
                Assert.Equal((string)cases[i, 1], UrdfTree.FormatG((double)cases[i, 0]));
            }
        }

        [Fact]
        public void FixedNumbersRoundTheBinaryValueLikePrintf()
        {
            Assert.Equal("0.12", UrdfTree.FormatFixed(0.125, 2));      // exact tie: to even
            Assert.Equal("2.67", UrdfTree.FormatFixed(2.675, 2));      // 2.67499999... in binary
            Assert.Equal("-0.00", UrdfTree.FormatFixed(-0.001, 2));
            Assert.Equal("123.46", UrdfTree.FormatFixed(123.456, 2));
            Assert.Equal("1.00000", UrdfTree.FormatFixed(1.0, 5));
            Assert.Equal("0.820", UrdfTree.FormatFixed(0.82, 3));
        }

        private static UrdfTree Parse(string xml)
        {
            return UrdfTree.FromElement(XElement.Parse(xml), "r.urdf");
        }

        [Fact]
        public void APdfIsWellFormed()
        {
            byte[] data = UrdfTreePdf.Build(Parse("<robot name=\"r\"><link name=\"a\"/><link name=\"b\"/>" +
                "<joint name=\"j\" type=\"fixed\"><parent link=\"a\"/><child link=\"b\"/></joint></robot>"),
                new List<UrdfTreeFinding>());
            string text = Encoding.GetEncoding(28591).GetString(data);
            Assert.StartsWith("%PDF-1.4\n", text);
            Assert.EndsWith("%%EOF\n", text);
            int xref = int.Parse(text.Substring(text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10).Split('\n')[0]);
            Assert.StartsWith("xref", text.Substring(xref));
            Assert.Contains("/BaseFont /Helvetica ", text);
            Assert.Contains("(a) Tj", text);
            Assert.Contains("(xyz: 0 0 0) Tj", text);
            Assert.Contains("0.000 0.000 1.000 RG", text);
        }

        [Fact]
        public void TheRootElementMustBeRobot()
        {
            Assert.Throws<InvalidDataException>(() => Parse("<sdf/>"));
        }

        [Fact]
        public void ThePdfIsNamedAfterTheRobotFile()
        {
            Assert.Equal(Path.Combine("pkg", "urdf", "demo_tree.pdf"),
                UrdfTreeExport.PdfPath(Path.Combine("pkg", "urdf", "demo.urdf")));
            Assert.Equal(Path.Combine("pkg", "urdf", "demo_tree.pdf"),
                UrdfTreeExport.PdfPath(Path.Combine("pkg", "urdf", "demo.xacro")));
        }

        private static string TempDirectory()
        {
            string directory = Path.Combine(Path.GetTempPath(), "sw2urdf_tree_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return directory;
        }

        [Fact]
        public void AFailureReturnsNullAndDoesNotThrow()
        {
            string directory = TempDirectory();
            try
            {
                string bad = Path.Combine(directory, "bad.urdf");
                File.WriteAllText(bad, "<robot name=\"r\"><link");
                Assert.Null(UrdfTreeExport.TryWrite(bad));
                Assert.Null(UrdfTreeExport.TryWrite(Path.Combine(directory, "missing.urdf")));
                Assert.Null(UrdfTreeExport.TryWrite(Path.Combine(directory, "r.urdf"),
                    () => throw new InvalidOperationException("broken")));
                Assert.Empty(Directory.GetFiles(directory, "*.pdf"));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static Robot BuildRobot()
        {
            Robot robot = new Robot { Name = "demo" };
            robot.BaseLink.Name = "base_link";
            Link arm = new Link(robot.BaseLink) { Name = "arm_link" };
            arm.Joint.Name = "arm_joint";
            arm.Joint.Type = "revolute";
            arm.Joint.Parent.Name = "base_link";
            arm.Joint.Child.Name = "arm_link";
            arm.Joint.Origin.SetXYZ(new double[] { 0.1, 0, 0.25 });
            arm.Joint.Axis.SetXYZ(new double[] { 0, 0, 1 });
            arm.Joint.Limit.Lower = -1;
            arm.Joint.Limit.Upper = 1;
            arm.Joint.Limit.Effort = 2;
            arm.Joint.Limit.Velocity = 3;
            arm.Inertial.Mass.Value = 1.5;
            arm.Inertial.Inertia.SetUrdfMomentMatrix(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 });
            robot.BaseLink.Inertial.Mass.Value = 2;
            robot.BaseLink.Inertial.Inertia.SetUrdfMomentMatrix(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 });
            robot.BaseLink.Children.Add(arm);
            return robot;
        }

        private static string PdfText(string path)
        {
            return Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(path));
        }

        [Fact]
        public void TheExportWritesThePdfOfThePlainUrdf()
        {
            ExportWritesThePdfOfThePlainUrdf(false, "demo.urdf");
        }

        [Fact]
        public void TheXacroExportWritesThePdfOfThePlainUrdfBeforeTheMacro()
        {
            ExportWritesThePdfOfThePlainUrdf(true, "demo.xacro");
        }

        private static void ExportWritesThePdfOfThePlainUrdf(bool xacro, string fileName)
        {
            string directory = TempDirectory();
            try
            {
                Robot robot = BuildRobot();
                robot.WriteXacro = xacro;
                string robotFile = Path.Combine(directory, fileName);
                XacroMacro.WriteRobotFile(robot, robotFile, xacro);
                string pdf = UrdfTreeExport.TryWrite(robot, robotFile, xacro);
                Assert.Equal(Path.Combine(directory, "demo_tree.pdf"), pdf);
                string text = PdfText(pdf);
                // The plain links and joints, not the macro call of the xacro robot file.
                Assert.Contains("(base_link) Tj", text);
                Assert.Contains("(arm_joint) Tj", text);
                Assert.Contains("(arm_link) Tj", text);
                Assert.Contains("(xyz: 0.1 0 0.25) Tj", text);
                Assert.DoesNotContain("prefix", text);
                Assert.Contains("(" + fileName + "  -  2 links, 1 joints, 0 errors, 0 warnings) Tj", text);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
