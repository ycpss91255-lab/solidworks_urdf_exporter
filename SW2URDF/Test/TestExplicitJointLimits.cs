using System;
using System.Linq;
using Moq;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Xunit;
using FakeAssembly = SW2URDF.Test.TestChosenJointType.FakeAssembly;

namespace SW2URDF.Test
{
    public class TestExplicitJointLimits
    {
        private static FakeAssembly CreateAssembly(bool angle, out Mock<Feature> feature,
            bool compute = true, bool userMadeReferences = true)
        {
            var assembly = new FakeAssembly(angle ? TestChosenJointType.Hinge : TestChosenJointType.Slide,
                angle ? "revolute" : "prismatic", userMadeReferences);
            assembly.Child.Joint.CoordinateSystemName = TestChosenJointType.Frame;
            assembly.Child.Joint.AxisName = TestChosenJointType.AxisName;
            assembly.Helper.SetField("ComputeJointLimits", compute);

            double reference = angle ? Math.PI / 2 : 0.02;
            var mate = assembly.AddLimitMate(angle ? swMateType_e.swMateANGLE : swMateType_e.swMateDISTANCE,
                -0.001, 0.002);
            feature = mate.As<Feature>();
            bool suppressed = false;
            feature.Setup(f => f.IsSuppressed()).Returns(() => suppressed);
            feature.Setup(f => f.SetSuppression2(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<object>()))
                .Callback((int action, int configuration, object names) =>
                    suppressed = action == (int)swFeatureSuppressionAction_e.swSuppressFeature)
                .Returns(true);
            if (angle)
            {
                var data = new Mock<AngleMateFeatureData>();
                data.SetupGet(d => d.Angle).Returns(reference);
                data.SetupGet(d => d.MinimumAngle).Returns(Math.PI / 3);
                data.SetupGet(d => d.MaximumAngle).Returns(Math.PI);
                feature.Setup(f => f.GetDefinition()).Returns(data.Object);
            }
            else
            {
                var data = new Mock<DistanceMateFeatureData>();
                data.SetupGet(d => d.Distance).Returns(reference);
                data.SetupGet(d => d.MinimumDistance).Returns(0.01);
                data.SetupGet(d => d.MaximumDistance).Returns(0.05);
                feature.Setup(f => f.GetDefinition()).Returns(data.Object);
            }

            double value = reference;
            var dimension = new Mock<Dimension>();
            dimension.SetupProperty(d => d.SystemValue, reference);
            Mock.Get(assembly.Exporter.ActiveSWModel).Setup(d => d.Parameter("D1@Limit1"))
                .Returns(dimension.Object);
            Mock.Get(assembly.Exporter.ActiveSWModel).Setup(d => d.ForceRebuild3(false))
                .Callback(() => value = dimension.Object.SystemValue).Returns(true);
            var math = new Mock<MathUtility>();
            var point = new Mock<MathPoint>();
            point.Setup(p => p.MultiplyTransform(It.IsAny<MathTransform>())).Returns(point.Object);
            point.SetupGet(p => p.ArrayData).Returns(() => new[] { 0, 0, angle ? 0 : reference - value });
            math.Setup(m => m.CreatePoint(It.IsAny<object>())).Returns(point.Object);
            math.Setup(m => m.CreateVector(It.IsAny<object>())).Returns((object data) =>
            {
                var vector = new Mock<MathVector>();
                var unit = (double[])data;
                vector.Setup(v => v.MultiplyTransform(It.IsAny<MathTransform>())).Returns(vector.Object);
                vector.SetupGet(v => v.ArrayData).Returns(() =>
                {
                    double turn = angle ? reference - value : 0;
                    return new[] { unit[0] * Math.Cos(turn) - unit[1] * Math.Sin(turn),
                        unit[0] * Math.Sin(turn) + unit[1] * Math.Cos(turn), unit[2] };
                });
                return vector.Object;
            });
            assembly.Exporter.swMath = math.Object;
            return assembly;
        }

        private static void CheckLimits(FakeAssembly assembly, double lower, double upper)
        {
            Assert.True(assembly.CreateJoint(), assembly.Error);
            var joint = assembly.Child.Joint;
            Assert.True(joint.Limit.HasRange(), "The explicit joint has no limit range");
            Assert.Equal(lower, joint.Limit.Lower, 12);
            Assert.Equal(upper, joint.Limit.Upper, 12);
            Assert.NotNull(joint.LimitInfo);
            Assert.Equal("Limit1", joint.LimitInfo.MateName);
            Assert.True(joint.LimitInfo.DirectionMeasured);
        }

        [Fact]
        public void ExplicitPrismaticUsesDistanceLimitsAlongTheChosenAxis()
        {
            CheckLimits(CreateAssembly(false, out _), -0.03, 0.01);
        }

        [Fact]
        public void ExplicitRevoluteUsesAngleLimitsAlongTheChosenAxis()
        {
            var assembly = CreateAssembly(true, out _);
            CheckLimits(assembly, -Math.PI / 2, Math.PI / 6);
            Assert.Equal("revolute", assembly.Child.Joint.Type);
        }

        [Fact]
        public void ExplicitJointWithUserMadeReferencesReadsLimitsAndLeavesTheMateUnsuppressed()
        {
            ExplicitJointReadsLimitsAndLeavesTheMateUnsuppressed(userMadeReferences: true);
        }

        [Fact]
        public void ExplicitJointWithGeneratedReferencesReadsLimitsAndLeavesTheMateUnsuppressed()
        {
            ExplicitJointReadsLimitsAndLeavesTheMateUnsuppressed(userMadeReferences: false);
        }

        private void ExplicitJointReadsLimitsAndLeavesTheMateUnsuppressed(bool userMadeReferences)
        {
            var assembly = CreateAssembly(false, out var feature, userMadeReferences: userMadeReferences);
            CheckLimits(assembly, -0.03, 0.01);
            var actions = feature.Invocations.Where(call => call.Method.Name == nameof(Feature.SetSuppression2))
                .Select(call => (swFeatureSuppressionAction_e)(int)call.Arguments[0]).ToArray();
            Assert.Equal(actions.Count(action => action == swFeatureSuppressionAction_e.swSuppressFeature),
                actions.Count(action => action == swFeatureSuppressionAction_e.swUnSuppressFeature));
            Assert.False(feature.Object.IsSuppressed());
        }

        [Fact]
        public void ExplicitPrismaticSkipsMateLimitsWhenDisabled()
        {
            var assembly = CreateAssembly(false, out var feature, compute: false);
            Assert.True(assembly.CreateJoint(), assembly.Error);
            Assert.False(assembly.Child.Joint.Limit.HasRange());
            Assert.Null(assembly.Child.Joint.LimitInfo);
            feature.Verify(f => f.SetSuppression2(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<object>()),
                Times.Never());
        }
    }
}
