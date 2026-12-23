using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>
    /// Disegna una pagina PDF con il motore di Windows (<c>Windows.Data.Pdf</c>).
    ///
    /// <para>
    /// Chiamato direttamente, senza la libreria di proiezione di Microsoft: peserebbe circa 25 MB prima della compressione, e
    /// l'eseguibile è già vicino ai 100 MB che GitHub accetta per un file. Sincrono: fuori dal thread UI.
    /// </para>
    /// </summary>
    internal static class ImmaginePdf
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(30);

        /// <summary>I punti PDF per ogni unità di <c>PdfPage.Size</c>, che è in 1/96 di pollice.</summary>
        private const double PuntiPerUnita = 72.0 / 96.0;

        /// <summary>La pagina <paramref name="indice"/> larga <paramref name="larghezza"/> pixel, pronta per qualunque thread.</summary>
        public static (BitmapSource Immagine, Size Formato, int Pagine) Disegna(byte[] pdf, int larghezza, int indice = 0)
        {
            ArgumentNullException.ThrowIfNull(pdf);
            object? documento = null, pagina = null, opzioni = null, ingresso = null, uscita = null;
            var memoriaUscita = SHCreateMemStream(null, 0);
            try
            {
                ingresso = SopraStream(SHCreateMemStream(pdf, (uint)pdf.Length));
                var statici = (IPdfDocumentStatics)Fabbrica("Windows.Data.Pdf.PdfDocument", typeof(IPdfDocumentStatics).GUID);
                documento = Risultato(statici.LoadFromStreamAsync(ingresso));
                var pdfDocumento = (IPdfDocument)documento;
                int pagine = (int)pdfDocumento.PageCount();
                pagina = pdfDocumento.GetPage((uint)indice);
                var pdfPagina = (IPdfPage)pagina;
                var misura = pdfPagina.Size();

                opzioni = Istanza("Windows.Data.Pdf.PdfPageRenderOptions");
                var scelte = (IPdfPageRenderOptions)opzioni;
                scelte.PutDestinationWidth((uint)larghezza);
                scelte.PutDestinationHeight((uint)Math.Round(larghezza * (double)misura.Altezza / misura.Larghezza));
                scelte.PutIsIgnoringHighContrast(1); // il documento è lo stesso con qualunque tema di Windows

                uscita = SopraStream(memoriaUscita);
                object disegno = pdfPagina.RenderWithOptionsToStreamAsync(uscita, opzioni);
                try { Attendi(disegno); }
                finally { Marshal.ReleaseComObject(disegno); }

                return (Decodifica(memoriaUscita), new Size(misura.Larghezza * PuntiPerUnita, misura.Altezza * PuntiPerUnita), pagine);
            }
            catch (COMException ex)
            {
                throw new DocumentoException($"Windows non riesce a leggere il PDF: {ex.Message}", causa: ex);
            }
            finally
            {
                foreach (var oggetto in new[] { opzioni, pagina, documento, ingresso, uscita, memoriaUscita })
                    if (oggetto is not null) Marshal.ReleaseComObject(oggetto);
            }
        }

        private static BitmapSource Decodifica(IStream stream)
        {
            stream.Stat(out var stato, 1);
            var dati = new byte[stato.cbSize];
            stream.Seek(0, 0, IntPtr.Zero);
            stream.Read(dati, dati.Length, IntPtr.Zero);

            var fotogramma = BitmapFrame.Create(new MemoryStream(dati), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var immagine = new FormatConvertedBitmap(fotogramma, PixelFormats.Bgr32, null, 0);
            // Una copia con i pixel già pronti: non tiene in vita il PNG e non decodifica più nulla.
            int passo = immagine.PixelWidth * 4;
            var pixel = new byte[passo * immagine.PixelHeight];
            immagine.CopyPixels(pixel, passo, 0);
            var finale = BitmapSource.Create(immagine.PixelWidth, immagine.PixelHeight, 96, 96, PixelFormats.Bgr32, null, pixel, passo);
            finale.Freeze();
            return finale;
        }

        // ------------------------------------------------------------------
        // Windows Runtime
        // ------------------------------------------------------------------

        private static object Fabbrica(string classe, Guid interfaccia)
        {
            WindowsCreateString(classe, classe.Length, out var nome);
            try
            {
                RoGetActivationFactory(nome, in interfaccia, out var fabbrica);
                return fabbrica;
            }
            finally
            {
                WindowsDeleteString(nome);
            }
        }

        private static object Istanza(string classe)
        {
            WindowsCreateString(classe, classe.Length, out var nome);
            try
            {
                RoActivateInstance(nome, out var istanza);
                return istanza;
            }
            finally
            {
                WindowsDeleteString(nome);
            }
        }

        private static object SopraStream(IStream stream)
        {
            var interfaccia = new Guid("905A0FE1-BC53-11DF-8C49-001E4FC686DA"); // IRandomAccessStream
            CreateRandomAccessStreamOverStream(stream, 0, in interfaccia, out var accesso);
            return accesso;
        }

        /// <summary>Aspetta un'operazione asincrona di Windows; ne lancia l'errore.</summary>
        private static void Attendi(object operazione)
        {
            var info = (IAsyncInfo)operazione;
            var limite = Environment.TickCount64 + (long)AttesaMassima.TotalMilliseconds;
            while (info.Status() == 0)
            {
                if (Environment.TickCount64 > limite)
                {
                    info.Cancel();
                    throw new DocumentoException("Windows non ha finito di disegnare il PDF in tempo. Riprova.");
                }
                Thread.Sleep(2);
            }
            int errore = info.ErrorCode();
            if (errore != 0) Marshal.ThrowExceptionForHR(errore);
        }

        private static object Risultato(object operazione)
        {
            try
            {
                Attendi(operazione);
                return ((IOperazioneSuPdfDocument)operazione).GetResults();
            }
            finally
            {
                Marshal.ReleaseComObject(operazione);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Misura
        {
            public float Larghezza;
            public float Altezza;
        }

        // Ogni interfaccia di Windows Runtime comincia con i tre metodi di IInspectable: .NET non li aggiunge più da sé.
        // L'ordine dei metodi è quello di windows.data.pdf.idl e non va cambiato.

        [ComImport, Guid("433A0B5F-C007-4788-90F2-08143D922599"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPdfDocumentStatics
        {
            void GetIids(); void GetRuntimeClassName(); void GetTrustLevel();
            void LoadFromFileAsync();
            void LoadFromFileWithPasswordAsync();
            [return: MarshalAs(UnmanagedType.IUnknown)] object LoadFromStreamAsync([MarshalAs(UnmanagedType.IUnknown)] object stream);
        }

        [ComImport, Guid("AC7EBEDD-80FA-4089-846E-81B77FF5A86C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPdfDocument
        {
            void GetIids(); void GetRuntimeClassName(); void GetTrustLevel();
            [return: MarshalAs(UnmanagedType.IUnknown)] object GetPage(uint indice);
            uint PageCount();
        }

        [ComImport, Guid("9DB4B0C8-5320-4CFC-AD76-493FDAD0E594"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPdfPage
        {
            void GetIids(); void GetRuntimeClassName(); void GetTrustLevel();
            void RenderToStreamAsync();
            [return: MarshalAs(UnmanagedType.IUnknown)]
            object RenderWithOptionsToStreamAsync([MarshalAs(UnmanagedType.IUnknown)] object stream, [MarshalAs(UnmanagedType.IUnknown)] object opzioni);
            void PreparePageAsync();
            uint Index();
            Misura Size();
        }

        [ComImport, Guid("3C98056F-B7CF-4C29-9A04-52D90267F425"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPdfPageRenderOptions
        {
            void GetIids(); void GetRuntimeClassName(); void GetTrustLevel();
            void GetSourceRect(); void PutSourceRect();
            uint GetDestinationWidth(); void PutDestinationWidth(uint valore);
            uint GetDestinationHeight(); void PutDestinationHeight(uint valore);
            void GetBackgroundColor(); void PutBackgroundColor();
            byte GetIsIgnoringHighContrast(); void PutIsIgnoringHighContrast(byte valore);
        }

        [ComImport, Guid("00000036-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAsyncInfo
        {
            void GetIids(); void GetRuntimeClassName(); void GetTrustLevel();
            uint Id();
            int Status();
            int ErrorCode();
            void Cancel();
            void Close();
        }

        /// <summary><c>IAsyncOperation&lt;PdfDocument&gt;</c>: l'identificativo deriva dalla sua firma ed è fisso.</summary>
        [ComImport, Guid("D6B166EC-099A-5EE2-AD2E-F4C88614AABB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IOperazioneSuPdfDocument
        {
            void GetIids(); void GetRuntimeClassName(); void GetTrustLevel();
            void PutCompleted(); void GetCompleted();
            [return: MarshalAs(UnmanagedType.IUnknown)] object GetResults();
        }

        [DllImport("combase.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void WindowsCreateString(string testo, int lunghezza, out IntPtr stringa);

        [DllImport("combase.dll")]
        private static extern int WindowsDeleteString(IntPtr stringa);

        [DllImport("combase.dll", PreserveSig = false)]
        private static extern void RoGetActivationFactory(IntPtr classe, in Guid interfaccia, [MarshalAs(UnmanagedType.IUnknown)] out object fabbrica);

        [DllImport("combase.dll", PreserveSig = false)]
        private static extern void RoActivateInstance(IntPtr classe, [MarshalAs(UnmanagedType.IUnknown)] out object istanza);

        [DllImport("shcore.dll", PreserveSig = false)]
        private static extern void CreateRandomAccessStreamOverStream(IStream stream, int opzioni, in Guid interfaccia,
            [MarshalAs(UnmanagedType.IUnknown)] out object accesso);

        [DllImport("shlwapi.dll")]
        private static extern IStream SHCreateMemStream([In] byte[]? dati, uint lunghezza);
    }
}
