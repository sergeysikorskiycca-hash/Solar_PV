using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace VisualAppBuilder.Models
{
    [DataContract]
    public sealed class ProjectDocument
    {
        [DataMember(Order = 1)]
        public int SchemaVersion { get; set; }

        [DataMember(Order = 2)]
        public string ProjectId { get; set; }

        [DataMember(Order = 3)]
        public string Name { get; set; }

        [DataMember(Order = 4)]
        public string AppVersion { get; set; }

        [DataMember(Order = 5)]
        public List<DesignElement> Elements { get; set; }

        public static ProjectDocument CreateNew()
        {
            return new ProjectDocument
            {
                SchemaVersion = 1,
                ProjectId = Guid.NewGuid().ToString("D"),
                Name = "Новый проект",
                AppVersion = "1.0.0",
                Elements = new List<DesignElement>()
            };
        }
    }
}
