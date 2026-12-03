using System.IO;
using System.Linq;
using SW2URDF.URDF;
using Xunit;

namespace SW2URDF.Test
{
    public class TestRequiredFieldsReport
    {
        [Fact]
        public void CollectorNamesTheMissingLimitFields()
        {
            Link baseLink = new Link { Name = "base_link" };
            Link child = new Link(baseLink) { Name = "cart_01" };
            baseLink.Children.Add(child);
            Joint joint = child.Joint;
            joint.Name = "cart_01_slide";
            joint.Type = "prismatic";
            joint.Parent.Name = baseLink.Name;
            joint.Child.Name = child.Name;
            Robot robot = new Robot { Name = "robot" };
            robot.SetBaseLink(baseLink);

            Assert.Equal("link[base_link]/link[cart_01]/joint[cart_01_slide]/limit @lower @upper @effort @velocity",
                Assert.Single(robot.CollectUnsatisfiedRequiredFields()));

            joint.Limit.Lower = 0;
            joint.Limit.Upper = 1;
            joint.Limit.Effort = 10;
            joint.Limit.Velocity = 2;
            Assert.Empty(robot.CollectUnsatisfiedRequiredFields());
        }

        [Fact]
        public void ExportReportsMissingLimitsAfterSavingMeshes()
        {
            using (FakeExport export = new FakeExport("base_link", "cart_01"))
            {
                Joint joint = export.Robot.BaseLink.Children.Single().Joint;
                joint.Name = "cart_01_slide";
                joint.Type = "prismatic";
                int savedMeshes = 0;
                export.OnSaveAs = path =>
                {
                    FakeExport.WriteStl(path);
                    savedMeshes++;
                    return true;
                };

                Assert.False(export.Helper.ExportRobot(true));

                string message = export.Messages.Last();
                Assert.Contains("joint[cart_01_slide]", message);
                Assert.Contains("@lower", message);
                Assert.Contains("@upper", message);
                Assert.Equal(2, savedMeshes);
                Assert.Equal(1, export.ProgressEnds);
                Assert.False(File.Exists(export.UrdfFile));
            }
        }
    }
}
