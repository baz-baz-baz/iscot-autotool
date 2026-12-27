using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>A che punto è un intervento, in poche parole.</summary>
    public sealed record FaseIntervento(LivelloStato Livello, string Testo)
    {
        /// <summary>Senza guardare il disco: per gli elenchi.</summary>
        public static FaseIntervento Di(Intervento i)
        {
            ArgumentNullException.ThrowIfNull(i);
            if (CatenaIntervento.Manca(i) is not null) return new(LivelloStato.Attenzione, "Da compilare");
            if (i.Concluso) return new(LivelloStato.Ok, "Completato");
            bool tutti = NomiFiorenza.FileDeiDocumenti(i).All(d => i.Generati.Keys.Contains(d, StringComparer.OrdinalIgnoreCase)); // si compilano uno alla volta: con la sola DDC non è ora della mail
            return new(LivelloStato.Attenzione, tutti ? "Mail da preparare" : "Da completare");
        }
    }

    /// <summary>Un documento dell'intervento e a che punto è.</summary>
    /// <param name="DaFirmare">È la dichiarazione, compilata ma senza la firma: la deve mettere il tecnico.</param>
    public sealed record RigaDocumento(DocumentoPrevisto Documento, StatoDocumento Stato, bool DaFirmare = false);

    /// <summary>Ciò che di un intervento c'è davvero in «work».</summary>
    /// <param name="Cartelle">Le cartelle LOG e DUMP che ci sono.</param>
    /// <param name="Vuote">Quante di queste non hanno ancora nessun file.</param>
    /// <param name="Archivi">Quanti <c>.zip</c> ci sono.</param>
    public sealed record StatoIntervento(int Cartelle, int Vuote, int Archivi, IReadOnlyList<RigaDocumento> Documenti)
    {
        /// <summary>In almeno una cartella c'è un file.</summary>
        public bool Scaricati => Cartelle > Vuote;

        /// <summary>C'è qualcosa di scaricato, o già compresso: solo allora LOG e DUMP sono un passo da fare. Non tutti gli interventi li richiedono.</summary>
        public bool DaMandare => Scaricati || Archivi > 0;

        /// <summary>Ogni cartella con dei file ha già il suo ZIP.</summary>
        public bool Compressi => Archivi > 0 && Archivi >= Cartelle - Vuote;

        /// <summary>Tocca il disco: fuori dal thread UI. Ciò che non si legge conta come mancante.</summary>
        public static StatoIntervento Leggi(Intervento i, ProfiloFiorenza profilo, string work)
        {
            ArgumentNullException.ThrowIfNull(i);
            int cartelle = 0, vuote = 0, archivi = 0;
            foreach (string cartella in i.CartelleLogDump().Select(c => Path.Combine(work, c)))
            {
                if (File.Exists(cartella + ".zip")) archivi++;
                if (!Directory.Exists(cartella)) continue;
                cartelle++;
                try { if (!Directory.EnumerateFiles(cartella, "*", SearchOption.AllDirectories).Any()) vuote++; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return new StatoIntervento(cartelle, vuote, archivi,
                [.. DocumentiIntervento.Previsti(i, profilo).Select(d => Riga(i, d, DocumentiIntervento.Stato(i, d, work, DocumentiIntervento.ImprontaDati(i, d, profilo)), work))]);
        }

        private static RigaDocumento Riga(Intervento i, DocumentoPrevisto d, StatoDocumento stato, string work) =>
            new(d, stato, d.Pagina == ImcFiorenzaSiteModule.ChiaveDdc && stato == StatoDocumento.Pronto && d.File.All(f => DocumentiIntervento.SenzaFirma(i, f, work)));

        /// <summary>Che cosa resta da fare al tecnico.</summary>
        public string ProssimoPasso(Intervento i)
        {
            ArgumentNullException.ThrowIfNull(i);
            if (CatenaIntervento.Manca(i) is { } manca) return manca;
            if (Documenti.Any(d => d.Stato is StatoDocumento.Mancante or StatoDocumento.Superato or StatoDocumento.AltroTimbro))
                return i.Concluso ? "Le mail sono già preparate, ma i documenti non sono più quelli: se servono aggiornati, premi di nuovo «Prepara mail»."
                    : "Dati completi: i documenti si compilano da soli passando alla scheda dopo.";
            if (i.Concluso) return "Controlla le mail in Outlook e inviale.";
            return Documenti.Any(d => d.DaFirmare) ? "Firma la DDC e salvala con lo stesso nome, poi premi «Prepara mail» nella scheda «Email»." : "Documenti pronti: premi «Prepara mail» nella scheda «Email».";
        }
    }
}
