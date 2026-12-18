using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PersonalAutomationTool.Modules.Verifiche
{
    /// <summary>
    /// Evento del bus (§6.1-quinquagies di PROJECT_MEMORY.md): il modulo VERIFICHE ha applicato una nuova
    /// lettura dei file con aggiunte o rimozioni reali. Mai alla prima lettura, mai per un file solo
    /// risalvato.
    /// </summary>
    /// <param name="Notificabile">
    /// Falso durante e subito dopo una "Verifica Eseguita" fatta da qui: la variazione è opera dell'utente
    /// stesso, che la vede comunque a video.
    /// </param>
    public sealed record VerificheAggiornate(VerificheVariazioni Variazioni, bool Notificabile) : Core.Cantieri.IEventoDiCantiere
    {
        /// <summary>I file VERIFICHE sono di IMC AV Milano.</summary>
        public Core.Cantieri.SiteId SiteId => Core.Cantieri.SiteId.Milano;


        /// <summary>Le variazioni da segnalare con una notifica di sistema, se ce ne sono.</summary>
        public VerificheVariazioni? DaNotificare => Notificabile ? Variazioni : null;
    }

    /// <summary>Variazioni di una flotta in un aggiornamento: quante righe aggiunte e rimosse, e da quali file.</summary>
    /// <param name="Flotta">"500", "700" o "1000".</param>
    /// <param name="FileSorgente">Percorsi completi dei file Excel letti per la flotta.</param>
    public sealed record VariazioneFlotta(string Flotta, int Aggiunte, int Rimosse, IReadOnlyList<string> FileSorgente);

    /// <summary>
    /// Un aggiornamento del modulo VERIFICHE con variazioni reali, così come viene segnalato fuori dal
    /// modulo: da <c>VerificheViewModel.VariazioniRilevate</c> ad <c>App</c>, che ne fa la notifica di sistema
    /// e lo usa come contesto del clic su di essa (§6.1-quadragies-novies di PROJECT_MEMORY.md).
    /// </summary>
    public sealed class VerificheVariazioni
    {
        /// <summary>Limiti della notifica di Windows (campi di <c>NOTIFYICONDATAW</c>), terminatore escluso.</summary>
        internal const int MaxTitolo = 63;
        internal const int MaxTesto = 255;

        public VerificheVariazioni(IReadOnlyList<VariazioneFlotta> flotte)
        {
            ArgumentNullException.ThrowIfNull(flotte);
            Flotte = flotte;
        }

        public IReadOnlyList<VariazioneFlotta> Flotte { get; }

        public int TotaleAggiunte => Flotte.Sum(f => f.Aggiunte);

        public int TotaleRimosse => Flotte.Sum(f => f.Rimosse);

        public string Titolo => "Verifiche aggiornate";

        /// <summary>
        /// Una riga per flotta: file aggiornato e riepilogo, es.
        /// <c>ETR500 · Verifiche ETR500 240826 21_36 Rossi.xlsx: +2 verifiche aggiunte, -1 verifica rimossa</c>.
        /// Troncato al limite della notifica di Windows.
        /// </summary>
        public string Testo
        {
            get
            {
                var righe = Flotte
                    .Where(f => f.Aggiunte > 0 || f.Rimosse > 0)
                    .Select(f =>
                    {
                        string file = string.Join(", ", f.FileSorgente.Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase));
                        string intestazione = file.Length > 0 ? $"ETR{f.Flotta} · {file}" : $"ETR{f.Flotta}";
                        return $"{intestazione}: {Riepilogo(f.Aggiunte, f.Rimosse)}";
                    });

                string testo = string.Join("\n", righe);
                return testo.Length <= MaxTesto ? testo : testo[..(MaxTesto - 1)] + "…";
            }
        }

        /// <summary>
        /// <c>+2 verifiche aggiunte, -1 verifica rimossa</c>, con singolare e plurale corretti; una delle due
        /// parti manca se vale zero.
        /// </summary>
        internal static string Riepilogo(int aggiunte, int rimosse)
        {
            var parti = new List<string>(2);
            if (aggiunte > 0) parti.Add(aggiunte == 1 ? "+1 verifica aggiunta" : $"+{aggiunte} verifiche aggiunte");
            if (rimosse > 0) parti.Add(rimosse == 1 ? "-1 verifica rimossa" : $"-{rimosse} verifiche rimosse");
            return string.Join(", ", parti);
        }
    }
}
