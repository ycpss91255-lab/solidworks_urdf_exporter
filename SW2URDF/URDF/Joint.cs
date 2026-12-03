using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Forms;
using System.Xml;

namespace SW2URDF.URDF
{
    //The joint class. There is one for every link but the base link
    [DataContract(IsReference = true, Namespace = "http://schemas.datacontract.org/2004/07/SW2URDF")]
    public class Joint : URDFElement
    {
        public static readonly List<string> AvailableTypes = new List<string>
        {
            "revolute", "continuous", "prismatic", "fixed", "floating", "planar"
        };

        [DataMember]
        private readonly URDFAttribute NameAttribute;

        public string Name
        {
            get => (string)NameAttribute.Value;
            set => NameAttribute.Value = value;
        }

        [DataMember]
        private readonly URDFAttribute TypeAttribute;

        public string Type
        {
            get => (string)TypeAttribute.Value;
            set => TypeAttribute.Value = value;
        }

        [DataMember]
        public readonly Origin Origin;

        [DataMember]
        public readonly ParentLink Parent;

        [DataMember]
        public readonly ChildLink Child;

        [DataMember]
        public readonly Axis Axis;

        [DataMember]
        public readonly Limit Limit;

        [DataMember]
        public readonly Calibration Calibration;

        [DataMember]
        public readonly Dynamics Dynamics;

        [DataMember]
        public readonly SafetyController Safety;

        [DataMember(IsRequired = false)]
        public readonly Mimic Mimic;

        [DataMember]
        public string CoordinateSystemName;

        [DataMember]
        public string AxisName;

        // Where the limits came from, for the joint form only. Not serialised, so the saved
        // configuration and the URDF do not change.
        public LimitMateInfo LimitInfo;

        // The mimics that name this joint, found by Mimic.FindTargets. Not serialised.
        internal List<Mimic> MimickedBy;

        public Joint() : base("joint", false)
        {
            Origin = new Origin(false);
            Parent = new ParentLink();
            Child = new ChildLink();
            Axis = new Axis();

            Limit = new Limit();
            Calibration = new Calibration();
            Dynamics = new Dynamics();
            Safety = new SafetyController();
            Mimic = new Mimic();

            NameAttribute = new URDFAttribute("name", true, "");
            TypeAttribute = new URDFAttribute("type", true, "");

            Attributes.Add(NameAttribute);
            Attributes.Add(TypeAttribute);

            ChildElements.Add(Origin);
            ChildElements.Add(Parent);
            ChildElements.Add(Child);
            ChildElements.Add(Axis);

            ChildElements.Add(Limit);
            ChildElements.Add(Calibration);
            ChildElements.Add(Dynamics);
            ChildElements.Add(Safety);
            ChildElements.Add(Mimic);
        }

        // ui only changes the shown caption of the joint type; Type always holds the URDF identifier.
        public void FillBoxes(TextBox boxName, ComboBox boxType, SW2URDF.UI.UiText ui = null)
        {
            boxName.Text = Name;
            boxType.Text = ui == null ? Type : ui.ComboDisplay(Type);
        }

        public void Update(TextBox boxName, ComboBox boxType, SW2URDF.UI.UiText ui = null)
        {
            Name = boxName.Text;
            MimickedBy?.ForEach(mimic => mimic.JointName = Name);
            Type = ui == null ? boxType.Text : ui.ComboValue(boxType.Text);
        }

        public override bool ElementContainsData()
        {
            return !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Type);
        }

        /// <summary>True for a joint that needs an axis and has none (0 0 0).</summary>
        public bool IsAxisMissing()
        {
            return (Type == "revolute" || Type == "continuous" || Type == "prismatic" || Type == "planar") &&
                Axis.X == 0.0 && Axis.Y == 0.0 && Axis.Z == 0.0;
        }

        private bool RequiresLimit => Type == "prismatic" || Type == "revolute";

        protected override IEnumerable<string> FindMissingChildFields(URDFElement child, string path)
        {
            if (child != Limit)
            {
                return base.FindMissingChildFields(child, path);
            }

            return RequiresLimit || Limit.ContainsDataForJointType(Type)
                ? Limit.FindMissingFields(path, RequiresLimit)
                : Enumerable.Empty<string>();
        }

        public override void WriteURDF(XmlWriter writer)
        {
            Limit.SetRequired(RequiresLimit);
            Limit.SetJointType(Type);
            base.WriteURDF(writer);
        }

        public override void AppendToCSVDictionary(List<string> context, OrderedDictionary dictionary)
        {
            string contextString = string.Join(".", context);

            string coordSysContext = contextString + ".CoordSysName";
            dictionary.Add(coordSysContext, CoordinateSystemName);

            string axisContext = contextString + ".AxisName";
            dictionary.Add(axisContext, AxisName);

            base.AppendToCSVDictionary(context, dictionary);
        }

        public override void SetElement(URDFElement externalElement)
        {
            base.SetElement(externalElement);

            // The base method already performs the type check, so we don't have to for this cast
            Joint joint = (Joint)externalElement;

            // These strings aren't kept as URDFAttribute objects and so they are tracked separately
            CoordinateSystemName = joint.CoordinateSystemName;
            AxisName = joint.AxisName;
            LimitInfo = joint.LimitInfo?.Clone();
        }

        public override void SetElementFromData(List<string> context, StringDictionary dictionary)
        {
            string contextString = string.Join(".", context);

            string coordSysContext = contextString + ".CoordSysName";
            CoordinateSystemName = dictionary[coordSysContext];

            string axisContext = contextString + ".AxisName";
            AxisName = dictionary[axisContext];

            base.SetElementFromData(context, dictionary);
        }

        public void SetJointKinematics(Joint joint)
        {
            CoordinateSystemName = joint.CoordinateSystemName;
            AxisName = joint.AxisName;
            Type = joint.Type;
            Axis.SetElement(joint.Axis);
            Origin.SetElement(joint.Origin);
        }

        public void SetJointNonKinematics(Joint joint)
        {
            Limit.SetElement(joint.Limit);
            Calibration.SetElement(joint.Calibration);
            Dynamics.SetElement(joint.Dynamics);
            Safety.SetElement(joint.Safety);
        }

        /// <summary>Whether following the mimics by name, beginning with this joint, leads back to this joint.</summary>
        public bool MimicsItself(ICollection<Joint> joints)
        {
            Joint current = this;
            // A chain without this joint can still end in a loop of others, so it is not followed for ever.
            for (int step = 0; step < joints.Count; step++)
            {
                string name = current.Mimic?.JointName;
                List<Joint> named = new List<Joint>();
                if (name != null)
                {
                    foreach (Joint joint in joints)
                    {
                        if (joint.Name == name)
                        {
                            named.Add(joint);
                        }
                    }
                }
                if (named.Count != 1)
                {
                    return false;
                }
                current = named[0];
                if (current == this)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
