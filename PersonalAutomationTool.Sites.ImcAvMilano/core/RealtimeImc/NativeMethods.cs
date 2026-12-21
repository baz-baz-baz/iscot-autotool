using System;
using System.Runtime.InteropServices;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc
{
    /// <summary>
    /// Funzioni Win32 P/Invoke per l'aggancio a un Outlook già aperto, senza mai avviarlo (§6.1-sexagies-ter di
    /// PROJECT_MEMORY.md): le usa solo <see cref="SorgenteOutlookRealtimeImc"/>. Stanno qui e non nella shell perché sono
    /// del dominio di questo sito (AUDIT_SITI.md §7.1). Nome della classe per convenzione .NET (CA1060/CA5392); solo
    /// dichiarazioni pure, la gestione d'errore vive nel chiamante. <c>ole32.dll</c> e <c>oleaut32.dll</c> sono componenti
    /// di sistema: nessuna dipendenza da distribuire con l'eseguibile.
    /// </summary>
    internal static class NativeMethods
    {
        /// <summary>Esito di <see cref="GetActiveObject"/> quando l'applicazione non è in esecuzione (o non è nella ROT).</summary>
        internal const int MK_E_UNAVAILABLE = unchecked((int)0x800401E3);

        /// <summary>Il CLSID registrato per un ProgID (es. <c>Outlook.Application</c>). Legge solo il registro: non avvia nulla.</summary>
        [DllImport("ole32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        internal static extern int CLSIDFromProgID(string lpszProgID, out Guid pclsid);

        /// <summary>
        /// L'istanza già in esecuzione di una classe COM, se c'è. A differenza di <c>Activator.CreateInstance</c>
        /// non avvia mai il programma. È il <c>Marshal.GetActiveObject</c> del .NET Framework, che .NET non ha più.
        /// </summary>
        [DllImport("oleaut32.dll", ExactSpelling = true)]
        internal static extern int GetActiveObject(ref Guid rclsid, IntPtr pvReserved, [MarshalAs(UnmanagedType.IUnknown)] out object? ppunk);
    }
}
