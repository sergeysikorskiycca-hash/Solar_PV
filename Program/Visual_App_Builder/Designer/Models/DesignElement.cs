using System.Runtime.Serialization;

namespace VisualAppBuilder.Models
{
    [DataContract]
    public sealed class DesignElement
    {
        [DataMember(Order = 1)]
        public string Id { get; set; }

        [DataMember(Order = 2)]
        public string Type { get; set; }

        [DataMember(Order = 3)]
        public string Name { get; set; }

        [DataMember(Order = 4)]
        public string Text { get; set; }

        [DataMember(Order = 5)]
        public double X { get; set; }

        [DataMember(Order = 6)]
        public double Y { get; set; }

        [DataMember(Order = 7)]
        public double Width { get; set; }

        [DataMember(Order = 8)]
        public double Height { get; set; }

        [DataMember(Order = 9)]
        public string Foreground { get; set; }

        [DataMember(Order = 10)]
        public string Background { get; set; }
    }
}
