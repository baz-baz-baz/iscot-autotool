using System.Collections.Generic;
using System.Windows;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>I file trascinati da Esplora file su una pagina di Fiorenza. Un testo trascinato fra i campi resta affare dei campi.</summary>
    internal static class FileLasciati
    {
        public static void Accetta(DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }

        /// <summary>I percorsi; vuoto se non sono file.</summary>
        public static IReadOnlyList<string> Prendi(DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] file) return [];
            e.Handled = true;
            return file;
        }
    }
}
