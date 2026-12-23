using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace PersonalAutomationTool.Avvio
{
    /// <summary>Un motivo per cui il programma non si è potuto scaricare, già scritto per chi sta davanti al PC.</summary>
    internal sealed class ErroreInstallazione : Exception
    {
        public ErroreInstallazione(string messaggio, Exception? causa = null) : base(messaggio, causa) { }
    }

    /// <summary>
    /// Il programma completo su questo PC: dov'è, se c'è, e come si scarica dall'ultima release pubblicata su GitHub.
    ///
    /// <para>
    /// Serve solo la prima volta. Da lì in poi il programma si aggiorna da sé a ogni avvio (<c>AutoUpdateService</c>), sostituendo il
    /// proprio file: qui non si confrontano versioni, o ci sarebbero due aggiornamenti in gara fra loro.
    /// </para>
    /// <para>
    /// Il file scaricato si usa solo se ha la grandezza e l'impronta SHA-256 dichiarate da GitHub. Fino ad allora ha un altro nome: un
    /// download interrotto non diventa mai un programma da aprire.
    /// </para>
    /// </summary>
    internal sealed class Installazione : IDisposable
    {
        internal const string Proprietario = "baz-baz-baz";
        internal const string Repository = "iscot-autotool";
        internal const string NomeEseguibile = "PersonalAutomationTool.exe";

        internal const string IndirizzoRelease = "https://api.github.com/repos/" + Proprietario + "/" + Repository + "/releases/latest";

        /// <summary>Da dove può arrivare il programma: le release di questo repository, e solo con HTTPS.</summary>
        internal const string InizioDownload = "https://github.com/" + Proprietario + "/" + Repository + "/releases/download/";

        private const string PrefissoImpronta = "sha256:";

        private readonly string _cartella;
        private readonly HttpClient _rete;
        private readonly TimeSpan _attesaMassima;

        /// <param name="cartella">La cartella del programma.</param>
        /// <param name="rete">Chi parla con la rete; i test ne passano uno finto.</param>
        /// <param name="attesaMassima">Dopo quanto silenzio della rete si smette di aspettare. Non limita la durata del download.</param>
        public Installazione(string cartella, HttpMessageHandler rete, TimeSpan attesaMassima)
        {
            _cartella = cartella;
            _attesaMassima = attesaMassima;
            _rete = new HttpClient(rete) { Timeout = Timeout.InfiniteTimeSpan };
            _rete.DefaultRequestHeaders.UserAgent.ParseAdd("iscot-autotool-avvio"); // senza, GitHub risponde 403
        }

        /// <summary>
        /// <c>%LOCALAPPDATA%\PersonalAutomationTool\app</c>: accanto a <c>updates</c>, dove il programma scarica i propri aggiornamenti, e
        /// fuori dalla cartella dei dati, che il reset sposta.
        /// </summary>
        public static string CartellaPredefinita => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PersonalAutomationTool", "app");

        public string Eseguibile => Path.Combine(_cartella, NomeEseguibile);

        public bool Presente => File.Exists(Eseguibile);

        /// <summary>
        /// Vero se Windows non ha aperto il programma perché il file è rovinato, e quindi va scaricato di nuovo: formato non valido (11,
        /// 193, 216) o file danneggiato (1392). Un blocco dell'antivirus o dell'azienda non lo è: riscaricare non servirebbe.
        /// </summary>
        public static bool Rovinato(Win32Exception errore) => errore.NativeErrorCode is 11 or 193 or 216 or 1392;

        /// <summary>Scarica l'ultima versione, la verifica e la mette al suo posto, anche sopra una rovinata.</summary>
        /// <param name="avanzamento">I byte scaricati e quelli totali.</param>
        /// <exception cref="ErroreInstallazione">Non è riuscito: il messaggio dice perché. Il file che c'era prima resta com'era.</exception>
        /// <exception cref="OperationCanceledException">L'ha interrotto l'utente.</exception>
        public async Task ScaricaAsync(Action<long, long> avanzamento, CancellationToken annullamento)
        {
            // Sempre lo stesso nome (c'è un avvio solo alla volta): ciò che resta di un download troncato da uno spegnimento si riscrive.
            string parziale = Eseguibile + ".scaricamento";
            try
            {
                Directory.CreateDirectory(_cartella);
                FileRelease file = await TrovaAsync(annullamento).ConfigureAwait(false);
                string impronta = await SalvaAsync(file, parziale, avanzamento, annullamento).ConfigureAwait(false);

                if (new FileInfo(parziale).Length != file.Grandezza || impronta != file.Impronta!.Substring(PrefissoImpronta.Length).ToLowerInvariant())
                    throw new ErroreInstallazione("Il file scaricato non è uguale a quello pubblicato, quindi non l'ho usato. Riprova.");

                await MettiAlSuoPostoAsync(parziale, annullamento).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ErroreInstallazione("Non riesco a salvare il programma su questo PC: " + ex.Message, ex);
            }
            finally
            {
                try { File.Delete(parziale); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* un file in più, senza effetti */ }
            }
        }

        public void Dispose() => _rete.Dispose();

        /// <summary>Il programma completo nell'ultima release: quello con il suo nome esatto, non il primo <c>.exe</c> che capita.</summary>
        private async Task<FileRelease> TrovaAsync(CancellationToken annullamento)
        {
            using var attesa = new AttesaRete(_attesaMassima, annullamento);
            Release? release = await attesa.Esegui(async () =>
            {
                using HttpResponseMessage risposta = await _rete.GetAsync(IndirizzoRelease, attesa.Token).ConfigureAwait(false);
                risposta.EnsureSuccessStatusCode();
                using Stream corpo = await risposta.Content.ReadAsStreamAsync().ConfigureAwait(false);
                return (Release?)new DataContractJsonSerializer(typeof(Release)).ReadObject(corpo);
            }).ConfigureAwait(false);

            FileRelease? file = release?.File?.FirstOrDefault(f => f.Nome == NomeEseguibile);
            if (file is null || file.Grandezza <= 0 || file.Indirizzo?.StartsWith(InizioDownload, StringComparison.Ordinal) != true ||
                file.Impronta?.StartsWith(PrefissoImpronta, StringComparison.Ordinal) != true)
                throw new ErroreInstallazione("Nell'ultima versione pubblicata su GitHub non trovo il programma da scaricare.");
            return file;
        }

        /// <returns>L'impronta SHA-256 di ciò che è stato scritto, in minuscolo.</returns>
        private async Task<string> SalvaAsync(FileRelease file, string destinazione, Action<long, long> avanzamento, CancellationToken annullamento)
        {
            using var attesa = new AttesaRete(_attesaMassima, annullamento);
            using HttpResponseMessage risposta = await attesa.Esegui(async () =>
            {
                HttpResponseMessage r = await _rete.GetAsync(file.Indirizzo, HttpCompletionOption.ResponseHeadersRead, attesa.Token).ConfigureAwait(false);
                return r.EnsureSuccessStatusCode();
            }).ConfigureAwait(false);

            using Stream corpo = await attesa.Esegui(() => risposta.Content.ReadAsStreamAsync()).ConfigureAwait(false);
            // Nel .NET Framework una lettura già cominciata non guarda il token: per fermarla si chiude la risposta.
            using CancellationTokenRegistration chiusura = attesa.Token.Register(risposta.Dispose);
            using var scrittura = new FileStream(destinazione, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
            using SHA256 sha = SHA256.Create();

            byte[] blocco = new byte[1 << 16];
            long scaricati = 0;
            avanzamento(0, file.Grandezza);
            while (true)
            {
                attesa.Ricomincia();
                int letti = await attesa.Esegui(() => corpo.ReadAsync(blocco, 0, blocco.Length, attesa.Token)).ConfigureAwait(false);
                if (letti == 0) break;

                sha.TransformBlock(blocco, 0, letti, null, 0);
                await scrittura.WriteAsync(blocco, 0, letti, annullamento).ConfigureAwait(false);
                scaricati += letti;
                if (scaricati > file.Grandezza) break; // più lungo del dichiarato: lo scarta il controllo, senza riempire il disco
                avanzamento(scaricati, file.Grandezza);
            }

            sha.TransformFinalBlock(blocco, 0, 0);
            return BitConverter.ToString(sha.Hash!).Replace("-", string.Empty).ToLowerInvariant();
        }

        /// <summary>L'antivirus tiene occupato per qualche istante un eseguibile appena scritto: si riprova per alcuni secondi.</summary>
        private async Task MettiAlSuoPostoAsync(string parziale, CancellationToken annullamento)
        {
            for (int tentativo = 1; ; tentativo++)
            {
                try
                {
                    if (File.Exists(Eseguibile)) File.Replace(parziale, Eseguibile, null);
                    else File.Move(parziale, Eseguibile);
                    return;
                }
                catch (Exception ex) when (tentativo < 10 && ex is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(500, annullamento).ConfigureAwait(false);
                }
            }
        }

        /// <summary>Un'operazione di rete che finisce, si annulla, o smette di aspettare: ogni altro errore di rete diventa una frase.</summary>
        private sealed class AttesaRete : IDisposable
        {
            private readonly CancellationTokenSource _fonte;
            private readonly CancellationToken _utente;
            private readonly TimeSpan _massima;

            public AttesaRete(TimeSpan massima, CancellationToken utente)
            {
                _massima = massima;
                _utente = utente;
                _fonte = CancellationTokenSource.CreateLinkedTokenSource(utente);
                Ricomincia();
            }

            public CancellationToken Token => _fonte.Token;

            public void Ricomincia() => _fonte.CancelAfter(_massima);

            public async Task<T> Esegui<T>(Func<Task<T>> operazione)
            {
                try
                {
                    return await operazione().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not ErroreInstallazione)
                {
                    _utente.ThrowIfCancellationRequested();
                    throw new ErroreInstallazione(_fonte.IsCancellationRequested
                        ? "La connessione si è fermata. Controlla la rete e riprova."
                        : "Non riesco a scaricare il programma da GitHub. Controlla la connessione a Internet e riprova.", ex);
                }
            }

            public void Dispose() => _fonte.Dispose();
        }

        [DataContract]
        private sealed class Release
        {
            [DataMember(Name = "assets")] public FileRelease[]? File { get; set; }
        }

        [DataContract]
        private sealed class FileRelease
        {
            [DataMember(Name = "name")] public string? Nome { get; set; }
            [DataMember(Name = "size")] public long Grandezza { get; set; }
            [DataMember(Name = "digest")] public string? Impronta { get; set; }
            [DataMember(Name = "browser_download_url")] public string? Indirizzo { get; set; }
        }
    }
}
