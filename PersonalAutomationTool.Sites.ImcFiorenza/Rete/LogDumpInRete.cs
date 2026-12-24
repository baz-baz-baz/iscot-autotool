using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Rete
{
    /// <summary>
    /// «LOG e DUMP in rete»: la connessione salvata su questo PC e l'invio, insieme. Un server mai visto si approva una volta: la sua identità si
    /// ricorda, e se un giorno cambia lo si dice.
    /// </summary>
    /// <param name="approva">Chiede al tecnico se fidarsi del server. Può essere chiamata da qualunque thread.</param>
    /// <param name="anomalia">Il log del sito.</param>
    public sealed class LogDumpInRete(ArchivioRete archivio, InvioInRete invio, Func<ConfigurazioneRete, IdentitaServer, bool> approva, Action<string, Exception?>? anomalia = null)
    {
        /// <summary>La connessione, se è completa; altrimenti null e il motivo, vuoto se non è mai stata scritta.</summary>
        public ConfigurazioneRete? Connessione(out string problema)
        {
            var configurazione = archivio.Leggi(out string? illeggibile);
            problema = illeggibile ?? configurazione?.Problema() ?? string.Empty;
            return configurazione is not null && problema.Length == 0 ? configurazione : null;
        }

        /// <summary>Aggiunge gli archivi al server. Lancia solo se annullato.</summary>
        public async Task<EsitoInvio> InviaAsync(ConfigurazioneRete configurazione, IReadOnlyList<string> file, IProgress<AvanzamentoInvio>? avanzamento, CancellationToken annullamento)
        {
            string impronta = configurazione.Impronta;
            var esito = await invio.InviaAsync(configurazione, file, identita => Approvata(configurazione, identita, ref impronta), avanzamento, annullamento).ConfigureAwait(false);
            // Solo dopo una connessione riuscita: un'identità approvata con la password sbagliata si richiede.
            if (esito.Connessione is null && impronta != configurazione.Impronta) Ricorda(configurazione with { Impronta = impronta });
            return esito;
        }

        /// <summary>Prova la connessione senza scrivere nulla sul server. Con l'esito torna l'identità approvata, da salvare con il resto.</summary>
        public async Task<(int Elementi, string? Problema, string Impronta)> ProvaAsync(ConfigurazioneRete configurazione)
        {
            string impronta = configurazione.Impronta;
            var (elementi, problema) = await invio.ProvaAsync(configurazione, identita => Approvata(configurazione, identita, ref impronta)).ConfigureAwait(false);
            return (elementi, problema, impronta);
        }

        private bool Approvata(ConfigurazioneRete configurazione, IdentitaServer identita, ref string impronta)
        {
            if (!approva(configurazione, identita)) return false;
            impronta = identita.Impronta;
            return true;
        }

        private void Ricorda(ConfigurazioneRete configurazione)
        {
            try { archivio.Salva(configurazione); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                anomalia?.Invoke("IMC Fiorenza: identità del server non ricordata, la si chiederà di nuovo", ex);
            }
        }
    }
}
