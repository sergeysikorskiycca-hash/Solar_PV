using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using VisualAppBuilder.Models;

namespace VisualAppBuilder.Services
{
    [DataContract]
    public sealed class RecoveryEnvelope
    {
        [DataMember(Order = 1)]
        public ProjectDocument Project { get; set; }

        [DataMember(Order = 2)]
        public string ProjectPath { get; set; }
    }

    public static class RecoveryService
    {
        private static string RecoveryDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "VisualAppBuilder", "Recovery");
            }
        }

        private static string RecoveryPath
        {
            get { return Path.Combine(RecoveryDirectory, "last-session.json"); }
        }

        public static void Save(ProjectDocument project, string projectPath)
        {
            if (project == null) throw new ArgumentNullException("project");
            Directory.CreateDirectory(RecoveryDirectory);

            var envelope = new RecoveryEnvelope
            {
                Project = project,
                ProjectPath = projectPath
            };
            var serializer = new DataContractJsonSerializer(typeof(RecoveryEnvelope));
            var temporary = RecoveryPath + ".tmp";
            var backup = RecoveryPath + ".bak";

            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                serializer.WriteObject(stream, envelope);
                stream.Flush(true);
            }

            if (File.Exists(RecoveryPath))
            {
                if (File.Exists(backup)) File.Delete(backup);
                File.Replace(temporary, RecoveryPath, backup);
            }
            else
            {
                File.Move(temporary, RecoveryPath);
            }
        }

        public static bool TryLoad(out RecoveryEnvelope envelope)
        {
            envelope = null;
            if (!File.Exists(RecoveryPath)) return false;

            try
            {
                var serializer = new DataContractJsonSerializer(typeof(RecoveryEnvelope));
                using (var stream = new FileStream(RecoveryPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    envelope = serializer.ReadObject(stream) as RecoveryEnvelope;
                }
                return envelope != null && envelope.Project != null;
            }
            catch
            {
                try
                {
                    var corruptPath = RecoveryPath + ".corrupt";
                    if (File.Exists(corruptPath)) File.Delete(corruptPath);
                    File.Move(RecoveryPath, corruptPath);
                }
                catch { }
                envelope = null;
                return false;
            }
        }

        public static void Clear()
        {
            foreach (var path in new[] { RecoveryPath, RecoveryPath + ".tmp", RecoveryPath + ".bak" })
            {
                try { if (File.Exists(path)) File.Delete(path); }
                catch { }
            }
        }
    }
}
