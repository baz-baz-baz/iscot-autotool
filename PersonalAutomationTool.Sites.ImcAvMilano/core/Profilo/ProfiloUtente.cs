using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo
{
    /// <summary>
    /// Nome, cognome e CID del tecnico che usa questo PC, impostati una volta dal riquadro in basso a sinistra
    /// della barra laterale (o da IMPOSTAZIONI). Servono solo a <b>precompilare</b> i campi in cui
    /// l'applicazione chiede chi sta lavorando: "Utente" in NUOVO INTERVENTO, il cognome di "Verifica
    /// eseguita" in VERIFICHE, nome e cognome del PASSAGGIO CONSEGNE. Ogni campo resta modificabile, perché
    /// capita di chiudere un intervento di un collega.
    /// </summary>
    /// <param name="Cid">Il CID del tecnico, facoltativo. È un testo: gli zeri iniziali contano. Per ora non precompila nulla.</param>
    public sealed partial record ProfiloUtente(string Nome, string Cognome, string Cid = "")
    {
        /// <summary>Profilo non ancora impostato: nessun campo viene precompilato.</summary>
        public static ProfiloUtente Vuoto { get; } = new(string.Empty, string.Empty);

        /// <summary>Né nome né cognome: un CID da solo non dice chi lavora.</summary>
        public bool IsVuoto => Nome.Length == 0 && Cognome.Length == 0;

        /// <summary>"Nome Cognome", senza spazi in eccesso; vuoto se il profilo è vuoto.</summary>
        public string NomeCompleto => $"{Nome} {Cognome}".Trim();

        /// <summary>
        /// Il valore che l'applicazione usa come "Utente": <b>sempre il cognome</b>, mai nome e cognome. È lo
        /// stesso "Utente" del nome delle cartelle LOG/DUMP (§5.1 di PROJECT_MEMORY.md) e del cognome di "Verifica
        /// eseguita". Ogni campo "Utente" passa da qui, così la regola sta in un punto solo.
        /// </summary>
        public string Utente => Cognome;

        /// <summary>
        /// Motivo per cui il profilo non si può salvare, o <see langword="null"/> se va bene. Il cognome è
        /// obbligatorio appena c'è un nome o un CID, perché è l'<see cref="Utente"/>: un profilo con il solo nome
        /// lascerebbe vuoti proprio i campi che deve precompilare. Tutto vuoto invece si può: nessun profilo.
        /// </summary>
        public string? ErroreSalvataggio()
        {
            var pulito = Normalizzato();
            return (pulito.Nome.Length > 0 || pulito.Cid.Length > 0) && pulito.Cognome.Length == 0
                ? "Manca il cognome: è quello che il programma usa come «Utente»."
                : null;
        }

        /// <summary>
        /// Iniziali per l'avatar della barra laterale (es. "MR"): la prima lettera del nome e quella del
        /// cognome, o le prime due di quello che c'è. Vuoto se il profilo è vuoto.
        /// </summary>
        public string Iniziali
        {
            get
            {
                string n = PrimaLettera(Nome), c = PrimaLettera(Cognome);
                if (n.Length > 0 && c.Length > 0) return (n + c).ToUpperInvariant();

                string presente = n.Length > 0 ? Nome : Cognome;
                return new string([.. presente.Where(char.IsLetterOrDigit).Take(2)]).ToUpperInvariant();
            }
        }

        private static string PrimaLettera(string testo)
        {
            foreach (char ch in testo)
            {
                if (char.IsLetterOrDigit(ch)) return ch.ToString();
            }
            return string.Empty;
        }

        /// <summary>
        /// Stesso profilo con nome, cognome e CID ripuliti: spazi ai bordi tolti e spazi interni ridotti a uno solo.
        /// Il cognome finisce nel nome delle cartelle LOG/DUMP, dove i separatori sono <b>spazi singoli</b>
        /// (§5.1 di PROJECT_MEMORY.md): uno spazio doppio romperebbe il parsing per posizione.
        /// </summary>
        public ProfiloUtente Normalizzato() => new(Pulisci(Nome), Pulisci(Cognome), Pulisci(Cid));

        private static string Pulisci(string? testo) =>
            string.IsNullOrWhiteSpace(testo) ? string.Empty : SpaziMultipli().Replace(testo.Trim(), " ");

        [GeneratedRegex(@"\s+")]
        private static partial Regex SpaziMultipli();
    }

    /// <summary>
    /// Regola unica con cui un campo precompilato segue i cambi di profilo, condivisa da tutte le schermate.
    /// </summary>
    public static class Precompilazione
    {
        /// <summary>
        /// Valore che un campo precompilato deve assumere quando il profilo passa da
        /// <paramref name="valoreProfiloPrecedente"/> a <paramref name="valoreProfiloNuovo"/>.
        ///
        /// <para>
        /// Il campo si aggiorna solo se è vuoto o contiene ancora il valore del profilo precedente: in quel
        /// caso nessuno l'ha toccato. Se invece il tecnico ci ha scritto un altro nome (per esempio sta
        /// chiudendo l'intervento di un collega), la modifica è sua e resta: si restituisce
        /// <see langword="null"/>, cioè "non toccare".
        /// </para>
        /// </summary>
        /// <returns>Il nuovo valore da scrivere, oppure <see langword="null"/> se il campo va lasciato com'è.</returns>
        public static string? NuovoValore(string? valoreCampo, string valoreProfiloPrecedente, string valoreProfiloNuovo)
        {
            string attuale = valoreCampo?.Trim() ?? string.Empty;
            bool nonModificato = attuale.Length == 0 ||
                                 string.Equals(attuale, valoreProfiloPrecedente, StringComparison.Ordinal);

            if (!nonModificato) return null;
            if (string.Equals(attuale, valoreProfiloNuovo, StringComparison.Ordinal)) return null;
            return valoreProfiloNuovo;
        }
    }
}
