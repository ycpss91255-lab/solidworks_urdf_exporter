using System.Runtime.Serialization;
using System.Windows.Forms;

namespace SW2URDF.URDF
{
    //The limit element of a joint.
    [DataContract(IsReference = true, Namespace = "http://schemas.datacontract.org/2004/07/SW2URDF")]
    public class Limit : URDFElement
    {
        [DataMember]
        private readonly URDFAttribute LowerAttribute;

        [DataMember]
        private readonly URDFAttribute UpperAttribute;

        [DataMember]
        private readonly URDFAttribute EffortAttribute;

        [DataMember]
        private readonly URDFAttribute VelocityAttribute;

        public double Lower
        {
            get => (double)LowerAttribute.Value;
            set => LowerAttribute.Value = value;
        }

        public double Upper
        {
            get => (double)UpperAttribute.Value;
            set => UpperAttribute.Value = value;
        }

        public double Effort
        {
            get => (double)EffortAttribute.Value;
            set => EffortAttribute.Value = value;
        }

        public double Velocity
        {
            get => (double)VelocityAttribute.Value;
            set => VelocityAttribute.Value = value;
        }

        /// <summary>True when both the lower and the upper limit have a value; Lower and Upper can only be read then.</summary>
        public bool HasRange()
        {
            return LowerAttribute.IsSet() && UpperAttribute.IsSet();
        }

        public Limit() : base("limit", false)
        {
            EffortAttribute = new URDFAttribute("effort", true, null);
            VelocityAttribute = new URDFAttribute("velocity", true, null);
            LowerAttribute = new URDFAttribute("lower", false, null);
            UpperAttribute = new URDFAttribute("upper", false, null);

            Attributes.Add(LowerAttribute);
            Attributes.Add(UpperAttribute);
            Attributes.Add(EffortAttribute);
            Attributes.Add(VelocityAttribute);
        }

        public void FillBoxes(TextBox boxLower, TextBox boxUpper,
            TextBox boxEffort, TextBox boxVelocity, string format)
        {
            boxLower.Text = LowerAttribute.GetTextFromDoubleValue(format);
            boxUpper.Text = UpperAttribute.GetTextFromDoubleValue(format);
            boxEffort.Text = EffortAttribute.GetTextFromDoubleValue(format);
            boxVelocity.Text = VelocityAttribute.GetTextFromDoubleValue(format);
        }

        public void SetValues(TextBox boxLower, TextBox boxUpper,
            TextBox boxEffort, TextBox boxVelocity)
        {
            if (string.IsNullOrWhiteSpace(boxLower.Text) &&
                string.IsNullOrWhiteSpace(boxUpper.Text) &&
                string.IsNullOrWhiteSpace(boxEffort.Text) &&
                string.IsNullOrWhiteSpace(boxVelocity.Text) &&
                !IsRequired())
            {
                // If all text boxes are empty and this element isn't required, then leave blank
                return;
            }
            SetValue(LowerAttribute, boxLower.Text);
            SetValue(UpperAttribute, boxUpper.Text);
            SetValue(EffortAttribute, boxEffort.Text);
            SetValue(VelocityAttribute, boxVelocity.Text);
        }

        // A blank box of a joint that needs limits leaves the value unset, which is reported as a missing
        // required field; a 0 nobody typed would be exported as a limit.
        private void SetValue(URDFAttribute attribute, string text)
        {
            if (IsRequired() && string.IsNullOrWhiteSpace(text))
            {
                attribute.Value = null;
            }
            else
            {
                attribute.SetDoubleValueFromString(text);
            }
        }

        public override void SetRequired(bool required)
        {
            base.SetRequired(required);
            UpperAttribute.SetRequired(required);
            LowerAttribute.SetRequired(required);
        }

        protected override bool IsAttributeRequired(URDFAttribute attribute, bool? required)
        {
            return IsRangeAttribute(attribute)
                ? required ?? IsRequired()
                : base.IsAttributeRequired(attribute, required);
        }

        private bool IsRangeAttribute(URDFAttribute attribute)
        {
            return attribute == LowerAttribute || attribute == UpperAttribute;
        }

        // The type of the joint decides what is exported. The values that are not exported stay, so they
        // are still there when the joint gets its earlier type again. Not serialized.
        private string jointType;

        public void SetJointType(string type)
        {
            jointType = type;
        }

        protected override bool WritesAttribute(URDFAttribute attribute)
        {
            return WritesAttributeForJointType(attribute, jointType);
        }

        private bool WritesAttributeForJointType(URDFAttribute attribute, string type)
        {
            return type != "fixed" && !(IsRangeAttribute(attribute) && type == "continuous");
        }

        internal bool ContainsDataForJointType(string type)
        {
            return Attributes.Exists(attribute => attribute.IsSet() && WritesAttributeForJointType(attribute, type));
        }

        public override bool ElementContainsData()
        {
            return ContainsDataForJointType(jointType);
        }

        /// <summary>Clears the values of blank boxes, for a joint that can do without limits.</summary>
        public void UnsetBlank(TextBox boxLower, TextBox boxUpper, TextBox boxEffort, TextBox boxVelocity)
        {
            UnsetBlank(LowerAttribute, boxLower);
            UnsetBlank(UpperAttribute, boxUpper);
            UnsetBlank(EffortAttribute, boxEffort);
            UnsetBlank(VelocityAttribute, boxVelocity);
        }

        private static void UnsetBlank(URDFAttribute attribute, TextBox box)
        {
            if (string.IsNullOrWhiteSpace(box.Text))
            {
                attribute.Value = null;
            }
        }
    }
}
