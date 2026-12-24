using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi
{
    /// <summary>
    /// Dove IMC AV Milano trova i dati condivisi: la cartella SharePoint scelta dal committente, sincronizzata da OneDrive sotto
    /// "Hitachi Group", e i nomi dei suoi file. Nessun percorso personale: la radice si risolve su ogni PC.
    ///
    /// <para>
    /// <b>Un altro posto.</b> In <c>paths_config.json</c> (cartella del sito) <c>CartellaDatiCondivisi</c> indica direttamente la
    /// cartella con quei file e vince su tutto; <c>HitachiGroupRootOverride</c> sposta l'intera radice. Senza override si prova
    /// anche la giunzione <c>C:\SP_Sync</c>, usata dove i percorsi sarebbero troppo lunghi.
    /// </para>
    /// </summary>
    public static class CartellaCondivisa
    {
        /// <summary>I treni: solo la tabella <c>flotte</c>.</summary>
        public const string NomeTreni = "train_software.db";

        /// <summary>La rubrica: la tabella <c>indirizzi_email</c>.</summary>
        public const string NomeRubrica = "emails.db";

        /// <summary>I destinatari delle mail per flotta e azione.</summary>
        public const string NomeDestinatari = "destinatari_predefiniti.json";

        /// <summary>Gli strumenti di misura: la tabella <c>strumenti</c>.</summary>
        public const string NomeStrumenti = "strumenti_milano.db";

        internal const string Giunzione = @"C:\SP_Sync";

        /// <summary>Sotto "Hitachi Group".</summary>
        internal static readonly string[] Segmenti = ["SSB_SST - Interventi ETR500", "OLD MAGAZZINO ETR500 MILANO"];

        /// <summary>
        /// La cartella su questo PC. Se non esiste da nessuna parte, quella dove il programma se l'aspetterebbe: serve per dirlo
        /// all'utente e per accorgersi quando compare. Tocca il disco: fuori dal thread UI.
        /// </summary>
        public static string Risolvi() => Risolvi(
            HitachiPathResolver.LeggiOverrideCartellaDati(), HitachiPathResolver.ResolveRoot(), Giunzione,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify), Directory.Exists);

        internal static string Risolvi(string? cartellaIndicata, string? radiceHitachi, string giunzione, string profiloUtente, Func<string, bool> esiste)
        {
            // Indicata a mano: si usa quella anche se ora non c'è. Ripiegare su un'altra leggerebbe in silenzio i dati sbagliati.
            if (!string.IsNullOrWhiteSpace(cartellaIndicata) && Path.IsPathFullyQualified(cartellaIndicata)) return cartellaIndicata;

            return Candidate(radiceHitachi, giunzione).FirstOrDefault(esiste)
                ?? HitachiPathResolver.CombinaSottoPercorso(profiloUtente, radiceHitachi, [HitachiPathResolver.NomeCartellaRadice, .. Segmenti]);
        }

        private static IEnumerable<string> Candidate(string? radiceHitachi, string giunzione)
        {
            if (radiceHitachi is not null) yield return Path.Combine([radiceHitachi, .. Segmenti]);
            yield return Path.Combine([giunzione, HitachiPathResolver.NomeCartellaRadice, .. Segmenti]);
            yield return Path.Combine([giunzione, .. Segmenti]);
        }
    }
}
