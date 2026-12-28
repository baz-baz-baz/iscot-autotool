using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza
{
    /// <summary>Una cartella temporanea in cui per un po' non si può scrivere né eliminare, come una cartella SharePoint in sola lettura.</summary>
    internal sealed class SolaLettura : IDisposable
    {
        private readonly DirectoryInfo _cartella;
        private readonly FileSystemAccessRule _regola = new(WindowsIdentity.GetCurrent().User!,
            FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Deny);

        public SolaLettura(string cartella)
        {
            if (!Path.GetFullPath(cartella).StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Solo cartelle temporanee.", nameof(cartella));
            _cartella = new DirectoryInfo(cartella);
            Cambia(permessi => permessi.AddAccessRule(_regola));
        }

        public void Dispose() => Cambia(permessi => permessi.RemoveAccessRule(_regola));

        private void Cambia(Action<DirectorySecurity> come)
        {
            var permessi = _cartella.GetAccessControl(AccessControlSections.Access);
            come(permessi);
            _cartella.SetAccessControl(permessi);
        }
    }
}
