using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>Interventi inventati, per tutti i test del cantiere.</summary>
    internal static class InterventoDiProva
    {
        public static readonly DateTime Giorno = new(2026, 12, 21);

        /// <summary>Un ETR522 (nel database ETR521-S1), con una o due cabine, già con tutto ciò che serve ai documenti.</summary>
        public static Intervento Crea(params string[] cabine)
        {
            if (cabine.Length == 0) cabine = ["2"];
            LavoroCabina[] lavori = [.. cabine.Select((c, n) => new LavoroCabina($"125003{n + 1}", "17", c, "ELO_ERTMS_BL3_02.02.B06 CR2", "100001234567"))];
            string treno = PianoIntervento.Sigla("ETR521-S1", "17");
            return new Intervento
            {
                Tipo = "ETR521-S1",
                Lavori = lavori,
                Giorno = Giorno,
                Tecnico = "Verdi M",
                Cartelle = [new CartellaPrevista(treno, [.. lavori.Select(l => $"SR{l.Ticket} LOG {PianoIntervento.Sigla("ETR521-S1", "17", l.Cabina)} {l.Software} 211226 Verdi")])],
                Avaria = "Eseguire ADR",
                Descrizione = "Eseguita ADR SCMT con esito positivo.",
                DataAvaria = "18/12/2026 - 08:27",
                OraInizio = "22:30",
                OraFine = "1:15",
            };
        }

        /// <summary>Le cartelle LOG e DUMP su disco, ognuna con un file.</summary>
        public static IReadOnlyList<string> SuDisco(Intervento intervento, string work)
        {
            string[] cartelle = [.. intervento.CartelleLogDump().Select(c => Path.Combine(work, c))];
            foreach (string cartella in cartelle)
            {
                Directory.CreateDirectory(cartella);
                File.WriteAllText(Path.Combine(cartella, "scaricato.log"), Path.GetFileName(cartella));
            }
            return cartelle;
        }
    }
}
