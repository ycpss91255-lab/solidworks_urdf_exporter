using log4net;
using SW2URDF.Utilities;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Xml;

namespace SW2URDF.URDF
{
    // Base class of each URDFElement. The goal is to minimize the amount of code in the derived classes;s
    [DataContract(IsReference = true, Namespace = "http://schemas.datacontract.org/2004/07/SW2URDF")]
    [KnownType("GetKnownTypes")]
    public class URDFElement : IExtensibleDataObject
    {
        protected static readonly ILog logger = Logger.GetLogger();

        [DataMember]
        protected readonly List<URDFElement> ChildElements;

        [DataMember]
        protected readonly List<URDFAttribute> Attributes;

        [DataMember]
        protected readonly string ElementName;

        [DataMember]
        protected bool required;

        private ExtensionDataObject ExtensionDataValue;

        public virtual ExtensionDataObject ExtensionData
        {
            get => ExtensionDataValue;
            set => ExtensionDataValue = value;
        }

        public URDFElement(string elementName, bool required)
        {
            ElementName = elementName;
            this.required = required;
            ChildElements = new List<URDFElement>();
            Attributes = new List<URDFAttribute>();
        }

        public bool IsRequired()
        {
            return required;
        }

        public virtual void SetRequired(bool required)
        {
            this.required = required;
        }

        /// <summary>Attributes written after the URDF attributes, such as a namespace declaration.</summary>
        protected virtual void WriteExtraAttributes(XmlWriter writer)
        {
        }

        /// <summary>False for an attribute that keeps its value but is not written to the URDF.</summary>
        protected virtual bool WritesAttribute(URDFAttribute attribute)
        {
            return true;
        }

        public virtual void WriteURDF(XmlWriter writer)
        {
            IReadOnlyList<string> missingFields = CollectUnsatisfiedRequiredFields();
            if (missingFields.Count > 0)
            {
                throw new Exception("Missing required URDF fields:" + Environment.NewLine +
                    string.Join(Environment.NewLine, missingFields));
            }

            if (!ElementContainsData())
            {
                return;
            }

            writer.WriteStartElement(ElementName);
            foreach (URDFAttribute attribute in Attributes)
            {
                if (attribute.Value != null && WritesAttribute(attribute))
                {
                    attribute.WriteURDF(writer);
                }
            }

            WriteExtraAttributes(writer);

            foreach (URDFElement child in ChildElements)
            {
                if (child.ElementContainsData())
                {
                    child.WriteURDF(writer);
                }
            }

            writer.WriteEndElement();
        }

        public virtual void AppendToCSVDictionary(List<string> context, OrderedDictionary dictionary)
        {
            string typeName = GetType().Name;
            List<string> updatedContext = new List<string>(context) { typeName };

            foreach (URDFAttribute att in Attributes)
            {
                if (att.Value != null)
                {
                    att.AppendToCSVDictionary(updatedContext, dictionary);
                }
            }

            foreach (URDFElement child in ChildElements)
            {
                child.AppendToCSVDictionary(updatedContext, dictionary);
            }
        }

        public virtual void SetElementFromData(List<string> context, StringDictionary dictionary)
        {
            string typeName = GetType().Name;
            List<string> updatedContext = new List<string>(context) { typeName };

            foreach (URDFAttribute att in Attributes)
            {
                att.SetValueFromData(updatedContext, dictionary);
            }

            foreach (URDFElement child in ChildElements)
            {
                child.SetElementFromData(updatedContext, dictionary);
            }
        }

        public void Unset()
        {
            foreach (URDFAttribute attribute in Attributes)
            {
                attribute.Value = null;
            }
            foreach (URDFElement child in ChildElements)
            {
                child.Unset();
            }
        }

        public virtual bool AreRequiredFieldsSatisfied()
        {
            return !FindMissingFields("").Any();
        }

        public IReadOnlyList<string> CollectUnsatisfiedRequiredFields()
        {
            return FindMissingFields("").ToList();
        }

        protected virtual bool IsAttributeRequired(URDFAttribute attribute, bool? required)
        {
            return attribute.GetIsRequired();
        }

        internal IEnumerable<string> FindMissingFields(string parentPath, bool? required = null)
        {
            string name = Attributes.Find(attribute => attribute.Name == "name")?.Value as string;
            string segment = string.IsNullOrEmpty(name) ? ElementName : ElementName + "[" + name + "]";
            string path = parentPath.Length == 0 ? segment : parentPath + "/" + segment;

            string[] missingAttributes = Attributes
                .Where(attribute => !attribute.IsSet() && IsAttributeRequired(attribute, required))
                .Select(attribute => "@" + attribute.Name)
                .ToArray();
            if (missingAttributes.Length > 0)
            {
                yield return path + " " + string.Join(" ", missingAttributes);
            }

            // The robot name is useful for its own fields. Descendant paths start at the base link.
            string childPath = this is Robot ? parentPath : path;
            foreach (URDFElement child in ValidationChildren())
            {
                foreach (string missing in FindMissingChildFields(child, childPath))
                {
                    yield return missing;
                }
            }
        }

        protected virtual IEnumerable<URDFElement> ValidationChildren()
        {
            return ChildElements;
        }

        protected virtual IEnumerable<string> FindMissingChildFields(URDFElement child, string path)
        {
            return child.IsRequired() || child.ElementContainsData()
                ? child.FindMissingFields(path)
                : Enumerable.Empty<string>();
        }

        public virtual bool ElementContainsData()
        {
            foreach (URDFAttribute attribute in Attributes)
            {
                if (attribute.Value != null)
                {
                    return true;
                }
            }

            foreach (URDFElement child in ChildElements)
            {
                if (child.ElementContainsData())
                {
                    return true;
                }
            }
            return false;
        }

        public static Type[] GetKnownTypes()
        {
            return new List<Type>(
                Assembly.GetExecutingAssembly().GetTypes().Where(_ => _.IsSubclassOf(typeof(URDFElement))))
            {
                typeof(double[])
            }.ToArray();
        }

        public virtual void SetElement(URDFElement externalElement)
        {
            if (externalElement.GetType() != GetType())
            {
                throw new Exception("URDFElements need to be the same type to set the internal values");
            }

            foreach (Tuple<URDFAttribute, URDFAttribute> pair in
                Enumerable.Zip(Attributes, externalElement.Attributes, Tuple.Create))
            {
                if (pair.Item2.Value != null && pair.Item2.Value.GetType() == typeof(double[]))
                {
                    double[] valueArray = (double[])pair.Item2.Value;
                    pair.Item1.Value = valueArray.Clone();
                }
                else
                {
                    pair.Item1.Value = pair.Item2.Value;
                }
            }

            foreach (Tuple<URDFElement, URDFElement> pair in
                Enumerable.Zip(ChildElements, externalElement.ChildElements, Tuple.Create))
            {
                pair.Item1.SetElement(pair.Item2);
            }
        }
    }
}
