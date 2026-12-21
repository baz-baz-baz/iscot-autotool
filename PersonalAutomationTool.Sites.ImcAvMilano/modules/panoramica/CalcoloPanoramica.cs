using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Panoramica
{
    /// <summary>Il colore con cui la Panoramica dice com'è una cosa. Mai decorativo.</summary>
    public enum Tono
    {
        Neutro,
        Info,
        Successo,
        Attenzione,
        Pericolo,
    }

    /// <summary>Dove porta un pulsante della Panoramica: lo esegue <c>MainWindow</c>, che possiede la navigazione.</summary>
    public enum AzionePanoramica
    {
        Interventi,
        ApriIntervento,
        NuovoIntervento,
        Verifiche,
        PassaggioConsegne,
        Impostazioni,
        Profilo,
    }

    /// <summary>Una voce di "Da fare adesso": ogni voce porta dove si risolve.</summary>
    /// <param name="Icona">Carattere di Segoe MDL2 Assets / Segoe Fluent Icons.</param>
    /// <param name="Argomento">Per <see cref="AzionePanoramica.ApriIntervento"/>: il percorso della cartella madre.</param>
    public sealed record VoceDaFare(Tono Tono, string Icona, string Titolo, string Dettaglio, string Pulsante,
        AzionePanoramica Azione, string? Argomento = null);

    /// <summary>Una cartella madre in LOG &amp; DUMP (un intervento in sospeso), con l'avanzamento se già letto.</summary>
    public sealed record InterventoInSospeso(string Nome, string Percorso, string Data, int Giorni, AvanzamentoIntervento? Avanzamento);

    /// <summary>Una verifica aperta: flotta ("500", "700", "1000") e treno come li dà il modulo VERIFICHE.</summary>
    public sealed record VerificaAperta(string Flotta, string Treno);

    /// <summary>Un treno del tabulato REALTIME IMC, per "Treni in cantiere oggi".</summary>
    /// <param name="Titolo">"IN CANTIERE", "IN ARRIVO", "USCITO", "RIGA CHIUSA".</param>
    /// <param name="Dettaglio">"entrato 08:42 · esce 16:10 · BIN 5".</param>
    /// <param name="Verifiche">Verifiche aperte per questo treno.</param>
    public sealed record TrenoNelTabulato(string Treno, StatoPresenza Stato, string Titolo, string Dettaglio, int Verifiche);

    /// <summary>Un numero in alto nella Panoramica, con la riga sotto.</summary>
    public sealed record Indicatore(int Valore, string Testo, Tono Tono);

    /// <summary>Tutto ciò da cui dipende "Da fare adesso", letto in un istante.</summary>
    public sealed record StatoPanoramica
    {
        public required DateTime Adesso { get; init; }
        public required bool LogDumpNonRaggiungibile { get; init; }
        public required bool ProfiloMancante { get; init; }
        public required IReadOnlyList<InterventoInSospeso> Interventi { get; init; }
        public required IReadOnlyList<TrenoNelTabulato> Treni { get; init; }
        /// <summary>Ultima modifica del PDF del tabulato; <see langword="null"/> se il tabulato non c'è.</summary>
        public required DateTime? DataTabulato { get; init; }
        public required bool ConsegneDaAggiornare { get; init; }
        public required int ZipDaInviare { get; init; }
        public required bool ReteConfigurata { get; init; }
    }

    /// <summary>
    /// I conti della Panoramica (§6.1-sexagies-septies di PROJECT_MEMORY.md), tutti funzioni pure: nessun file, nessuna
    /// UI. <see cref="PanoramicaViewModel"/> li chiama con i dati che i moduli hanno già in memoria.
    /// </summary>
    public static class CalcoloPanoramica
    {
        /// <summary>Oltre questi giorni un intervento in sospeso diventa giallo.</summary>
        public const int GiorniAttenzione = 7;

        /// <summary>Oltre questi giorni diventa rosso.</summary>
        public const int GiorniPericolo = 14;

        /// <summary>Quanti treni del tabulato mostra il riquadro, prima quelli con verifiche.</summary>
        public const int MassimoTreni = 10;

        private static readonly CultureInfo Italiano = CultureInfo.GetCultureInfo("it-IT");

        /// <summary>"Buongiorno, Mario"; senza profilo, solo il saluto.</summary>
        public static string Saluto(DateTime adesso, ProfiloUtente profilo)
        {
            string saluto = adesso.Hour < 5 ? "Buon lavoro"
                          : adesso.Hour < 13 ? "Buongiorno"
                          : adesso.Hour < 18 ? "Buon pomeriggio"
                          : "Buonasera";
            string nome = profilo.Nome.Length > 0 ? profilo.Nome : profilo.Cognome;
            return nome.Length > 0 ? $"{saluto}, {nome}" : saluto;
        }

        /// <summary>"LUNEDÌ 14 DICEMBRE 2026".</summary>
        public static string DataEstesa(DateTime adesso) =>
            adesso.ToString("dddd d MMMM yyyy", Italiano).ToUpper(Italiano);

        /// <summary>"Oggi", "Da ieri", "9 giorni".</summary>
        public static string Eta(int giorni) => giorni <= 0 ? "Oggi" : giorni == 1 ? "Da ieri" : $"{giorni} giorni";

        public static Tono TonoEta(int giorni) =>
            giorni > GiorniPericolo ? Tono.Pericolo : giorni > GiorniAttenzione ? Tono.Attenzione : Tono.Neutro;

        public static Indicatore Interventi(IReadOnlyList<InterventoInSospeso> interventi, bool logDumpNonRaggiungibile)
        {
            if (logDumpNonRaggiungibile) return new Indicatore(0, "LOG & DUMP non raggiungibile", Tono.Pericolo);

            int vecchi = interventi.Count(i => i.Giorni > GiorniAttenzione);
            return vecchi switch
            {
                0 => new Indicatore(interventi.Count, $"Nessuno in sospeso da oltre {GiorniAttenzione} giorni", Tono.Neutro),
                1 => new Indicatore(interventi.Count, $"1 in sospeso da oltre {GiorniAttenzione} giorni", Tono.Attenzione),
                _ => new Indicatore(interventi.Count, $"{vecchi} in sospeso da oltre {GiorniAttenzione} giorni", Tono.Attenzione),
            };
        }

        public static Indicatore Verifiche(int aperte, int nuove) => nuove switch
        {
            <= 0 => new Indicatore(aperte, "Nessuna novità dall'ultimo controllo", Tono.Neutro),
            1 => new Indicatore(aperte, "1 nuova dall'ultimo controllo", Tono.Info),
            _ => new Indicatore(aperte, $"{nuove} nuove dall'ultimo controllo", Tono.Info),
        };

        /// <summary>Treni con verifiche aperte che il tabulato dà in cantiere; sotto, quanti in arrivo.</summary>
        public static Indicatore TreniConVerifiche(IReadOnlyList<TrenoNelTabulato> treni, DateTime? dataTabulato, DateTime adesso)
        {
            if (dataTabulato is not { } data) return new Indicatore(0, "Tabulato REALTIME assente", Tono.Neutro);

            int inCantiere = treni.Count(t => t.Verifiche > 0 && t.Stato == StatoPresenza.InCantiere);
            if (data.Date != adesso.Date)
                return new Indicatore(inCantiere, string.Create(CultureInfo.InvariantCulture, $"Tabulato del {data:dd/MM}, non di oggi"), Tono.Attenzione);

            int inArrivo = treni.Count(t => t.Verifiche > 0 && t.Stato == StatoPresenza.InArrivo);
            return inArrivo switch
            {
                0 => new Indicatore(inCantiere, "Nessuno in arrivo", Tono.Neutro),
                1 => new Indicatore(inCantiere, "1 in arrivo", Tono.Neutro),
                _ => new Indicatore(inCantiere, $"{inArrivo} in arrivo", Tono.Neutro),
            };
        }

        public static Indicatore Zip(int daInviare, bool reteConfigurata) =>
            reteConfigurata
                ? new Indicatore(daInviare, "Connessione configurata", Tono.Neutro)
                : new Indicatore(daInviare, "Connessione non configurata", daInviare > 0 ? Tono.Attenzione : Tono.Neutro);

        /// <summary>
        /// I treni del tabulato da mostrare: in cantiere e in arrivo sempre, usciti o chiusi solo se hanno verifiche
        /// aperte. Prima quelli con verifiche, poi in cantiere, in arrivo, usciti; a parità, per nome. Lo stato è lo
        /// stesso della colonna TABULATO di VERIFICHE (<see cref="PresenzaTreno.Calcola"/>).
        /// </summary>
        public static IReadOnlyList<TrenoNelTabulato> Treni(TabulatoRealtimeImc? tabulato, IEnumerable<VerificaAperta> verifiche)
        {
            if (tabulato is null) return [];

            var verifichePerTreno = verifiche
                .Select(v => MaterialeRotabile.DaVerifica(v.Flotta, v.Treno))
                .OfType<MaterialeRotabile>()
                .GroupBy(m => m)
                .ToDictionary(g => g.Key, g => g.Count());

            var treni = new List<TrenoNelTabulato>();
            foreach (var materiale in tabulato.Materiali)
            {
                var presenza = PresenzaTreno.Calcola(tabulato, materiale);
                verifichePerTreno.TryGetValue(materiale, out int numero);

                bool inCantiereOInArrivo = presenza.Stato is StatoPresenza.InCantiere or StatoPresenza.InArrivo;
                bool conclusoConVerifiche = numero > 0 && presenza.Stato is StatoPresenza.Uscito or StatoPresenza.Chiuso;
                if (!inCantiereOInArrivo && !conclusoConVerifiche) continue;

                // Come la colonna TABULATO: per gli ETR1000 bitensione il nome con "I-F" dato dal foglio.
                string nome = tabulato.RighePer(materiale).Select(r => r.NomeTreno)
                    .FirstOrDefault(n => n is not null && n.Contains("I-F", StringComparison.Ordinal)) ?? materiale.Nome;

                treni.Add(new TrenoNelTabulato(nome, presenza.Stato, presenza.Titolo, presenza.Dettaglio, numero));
            }

            return treni
                .OrderByDescending(t => t.Verifiche > 0)
                .ThenBy(t => t.Stato switch
                {
                    StatoPresenza.InCantiere => 0,
                    StatoPresenza.InArrivo => 1,
                    StatoPresenza.Uscito => 2,
                    _ => 3,
                })
                .ThenBy(t => t.Treno, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// "Da fare adesso", dalla cosa più urgente: prima ciò che blocca il lavoro (LOG &amp; DUMP, interventi fermi da
        /// oltre <see cref="GiorniPericolo"/> giorni), poi i treni con verifiche in cantiere, poi gli avvisi.
        /// </summary>
        public static IReadOnlyList<VoceDaFare> DaFare(StatoPanoramica stato)
        {
            ArgumentNullException.ThrowIfNull(stato);
            var voci = new List<VoceDaFare>();

            if (stato.LogDumpNonRaggiungibile)
            {
                voci.Add(new VoceDaFare(Tono.Pericolo, Icone.Avviso, "La cartella LOG & DUMP non è raggiungibile",
                    "Unità scollegata o permessi mancanti: gli interventi non sono visibili finché la cartella non torna disponibile.",
                    "Controlla", AzionePanoramica.Impostazioni));
            }

            var perEta = stato.Interventi.OrderByDescending(i => i.Giorni).ThenBy(i => i.Nome, StringComparer.OrdinalIgnoreCase).ToList();

            foreach (var intervento in perEta.Where(i => i.Giorni > GiorniPericolo))
            {
                voci.Add(new VoceDaFare(Tono.Pericolo, Icone.Orologio, $"{intervento.Nome} è in sospeso da {intervento.Giorni} giorni",
                    CosaManca(intervento, tutto: true), "Apri intervento", AzionePanoramica.ApriIntervento, intervento.Percorso));
            }

            foreach (var treno in stato.Treni.Where(t => t.Verifiche > 0 && t.Stato == StatoPresenza.InCantiere))
            {
                string verifiche = treno.Verifiche == 1 ? "1 verifica aperta" : $"{treno.Verifiche} verifiche aperte";
                string dettaglio = treno.Dettaglio.Length > 0 ? $"{treno.Dettaglio} · {verifiche}" : verifiche;
                voci.Add(new VoceDaFare(Tono.Info, Icone.Treno, $"{treno.Treno} con verifiche è in cantiere", dettaglio,
                    "Vedi verifiche", AzionePanoramica.Verifiche));
            }

            if (stato.DataTabulato is { } data && data.Date != stato.Adesso.Date)
            {
                voci.Add(new VoceDaFare(Tono.Attenzione, Icone.Documento, "Il tabulato REALTIME IMC non è di oggi",
                    string.Create(CultureInfo.InvariantCulture,
                        $"È del {data:dd/MM} alle {data:HH:mm}: gli stati IN CANTIERE e IN ARRIVO potrebbero non essere attuali."),
                    "Vedi", AzionePanoramica.Verifiche));
            }

            if (stato.ConsegneDaAggiornare)
            {
                voci.Add(new VoceDaFare(Tono.Attenzione, Icone.Consegne, "Passaggio consegne: variazioni nei file VERIFICHE",
                    "I file VERIFICHE sono cambiati: il rapportino potrebbe essere da aggiornare.",
                    "Apri rapportino", AzionePanoramica.PassaggioConsegne));
            }

            foreach (var intervento in perEta.Where(i => i.Giorni > GiorniAttenzione && i.Giorni <= GiorniPericolo))
            {
                voci.Add(new VoceDaFare(Tono.Attenzione, Icone.Orologio, $"{intervento.Nome} è in sospeso da {intervento.Giorni} giorni",
                    CosaManca(intervento, tutto: false), "Apri intervento", AzionePanoramica.ApriIntervento, intervento.Percorso));
            }

            if (stato.ZipDaInviare > 0 && !stato.ReteConfigurata)
            {
                voci.Add(new VoceDaFare(Tono.Attenzione, Icone.Invio,
                    stato.ZipDaInviare == 1 ? "1 ZIP da inviare, ma la connessione non è configurata"
                                            : $"{stato.ZipDaInviare} ZIP da inviare, ma la connessione non è configurata",
                    "«LOG e DUMP in rete» chiede prima host e credenziali del server, salvati solo su questo PC.",
                    "Configura", AzionePanoramica.Impostazioni));
            }

            if (stato.ProfiloMancante)
            {
                voci.Add(new VoceDaFare(Tono.Info, Icone.Persona, "Imposta il tuo nome",
                    "Precompila l'«Utente» di Nuovo intervento, «Verifica eseguita» e il Passaggio consegne.",
                    "Imposta", AzionePanoramica.Profilo));
            }

            return voci;
        }

        /// <summary>
        /// Sotto il titolo di un intervento fermo: tutti i passi mancanti (<paramref name="tutto"/>) o solo il prossimo.
        /// Avanzamento non ancora letto: la data della cartella.
        /// </summary>
        internal static string CosaManca(InterventoInSospeso intervento, bool tutto)
        {
            if (intervento.Avanzamento is not { } avanzamento) return $"Cartella del {intervento.Data}";

            var mancanti = avanzamento.Passi.Where(p => p.Stato != StatoPasso.Fatto).Select(p => p.Prossimo).ToList();
            if (mancanti.Count == 0)
                return "Tutti i passi risultano fatti: se l'intervento è chiuso, la cartella si può eliminare.";

            return tutto
                ? "Da fare: " + string.Join(", ", mancanti.Select(PrimaMinuscola))
                : "Prossimo passo: " + PrimaMinuscola(mancanti[0]);
        }

        private static string PrimaMinuscola(string testo) =>
            testo.Length == 0 ? testo : char.ToLower(testo[0], Italiano) + testo[1..];
    }

    /// <summary>Caratteri di Segoe MDL2 Assets / Segoe Fluent Icons usati dalla Panoramica.</summary>
    public static class Icone
    {
        public const string Avviso = "";
        public const string Orologio = "";
        public const string Treno = "";
        public const string Documento = "";
        public const string Consegne = "";
        public const string Invio = "";
        public const string Persona = "";
        public const string Cartella = "";
        public const string NuovaCartella = "";
        public const string Verifiche = "";
        public const string Rinomina = "";
        public const string Posta = "";
        public const string Report = "";
        public const string Archivio = "";
        public const string Elimina = "";
        public const string Annulla = "";
        public const string Spunta = "";
    }
}
