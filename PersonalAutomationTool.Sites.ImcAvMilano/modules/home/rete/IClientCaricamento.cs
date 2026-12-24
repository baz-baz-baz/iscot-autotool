using System;
using System.Collections.Generic;
using System.IO;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete
{
    /// <summary>Che cosa identifica il server: chiave host SSH (SFTP) o certificato TLS (FTPS).</summary>
    public enum TipoIdentitaServer
    {
        ChiaveSsh,
        CertificatoTls
    }

    /// <summary>
    /// Identità presentata dal server durante la connessione, da far approvare all'utente se non
    /// coincide con quella già salvata (stesso comportamento di FileZilla con una chiave sconosciuta).
    /// </summary>
    /// <param name="Tipo">Chiave SSH o certificato TLS.</param>
    /// <param name="Impronta">Impronta attuale, nella forma mostrata a video (es. <c>ssh-ed25519 SHA256:...</c>).</param>
    /// <param name="ImprontaSalvata">Impronta approvata in passato per lo stesso server, se esiste.</param>
    public sealed record IdentitaServer(TipoIdentitaServer Tipo, string Impronta, string? ImprontaSalvata)
    {
        /// <summary>Vero se il server presenta un'identità diversa da quella già approvata (possibile intercettazione).</summary>
        public bool Cambiata => ImprontaSalvata is not null && !string.Equals(ImprontaSalvata, Impronta, StringComparison.Ordinal);
    }

    /// <summary>Esito del caricamento di un singolo file.</summary>
    public enum EsitoCaricamentoFile
    {
        Caricato,

        /// <summary>Il file esisteva già sul server al momento della scrittura: non è stato toccato.</summary>
        GiaPresente
    }

    /// <summary>
    /// Sessione verso il server, ridotta di proposito alle sole operazioni <b>non distruttive</b>
    /// ammesse dal pulsante "LOG e DUMP in rete": connessione, elenco e verifica di esistenza nella
    /// directory iniziale, creazione di un file <b>nuovo</b>.
    /// <para>
    /// Non esistono — e non vanno aggiunti — metodi per eliminare, rinominare, spostare, cambiare
    /// permessi, cambiare directory o sovrascrivere. Tutti i nomi passati sono nomi base semplici
    /// (validati da <see cref="CaricamentoReteService.NomeRemotoValido"/>), quindi ogni operazione
    /// avviene nella directory in cui il server posiziona l'utente al login.
    /// </para>
    /// </summary>
    public interface IClientCaricamento : IDisposable
    {
        /// <summary>Connessione e login. Restituisce la directory iniziale assegnata dal server.</summary>
        string Connetti();

        /// <summary>Nomi presenti nella directory iniziale (sola lettura).</summary>
        IReadOnlyList<string> ElencaDirectoryIniziale();

        /// <summary>Vero se nella directory iniziale esiste già un elemento con questo nome.</summary>
        bool Esiste(string nomeBase);

        /// <summary>Quanti byte ha il file sul server (sola lettura); null se il server non lo sa dire.</summary>
        long? Dimensione(string nomeBase);

        /// <summary>
        /// Crea <paramref name="nomeBase"/> nella directory iniziale con il contenuto di
        /// <paramref name="sorgente"/>. Non sovrascrive mai: se il file esiste già restituisce
        /// <see cref="EsitoCaricamentoFile.GiaPresente"/> senza modificarlo.
        /// </summary>
        EsitoCaricamentoFile CaricaNuovo(Stream sorgente, string nomeBase, Action<long> byteInviati);

        /// <summary>Chiude la sessione. Sicuro da chiamare più volte e anche se la connessione non è mai riuscita.</summary>
        void Disconnetti();
    }
}
