using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Attivita;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Panoramica;
using static PersonalAutomationTool.Tests.Core.RealtimeImc.PresenzaTrenoTests;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Tests.Core.RealtimeImc;

namespace PersonalAutomationTool.Tests.Modules.Panoramica
{
    /// <summary>
    /// Una Panoramica con dati finti e niente disco: il dispatcher è una coda che il test fa girare a mano, la lettura
    /// "fuori dal thread UI" è immediata. I campi si cambiano fra un aggiornamento e l'altro.
    /// </summary>
    internal sealed class PanoramicaDiProva
    {
        public DateTime Adesso = new(2026, 3, 14, 10, 0, 0);
        public ProfiloUtente Profilo = new("Mario", "Rossi");
        public bool LogDumpNonRaggiungibile;
        public List<InterventoInSospeso> Interventi =
        [
            new("ETR700 117", @"C:\LD\ETR700 117", "05/03/2026", 9, null),
            new("ETR1000 56", @"C:\LD\ETR1000 56", "14/03/2026", 0, null),
            new("ETR500 23", @"C:\LD\ETR500 23", "20/02/2026", 22, null),
        ];
        public List<VerificaAperta> Verifiche = [new("700", "31"), new("700", "31"), new("500", "23")];
        public int VerificheNuove = 2;
        public bool ConsegneDaAggiornare;
        public TabulatoRealtimeImc? Tabulato = Tabulato(
            Ingresso("700-031", "08:00", reale: "08.10", binario: "FAP 2"),
            Ingresso("500-023", "12:00"),
            Ingresso("700-012", "07:00", reale: "07.05"));
        public bool ReteConfigurata;
        public HashSet<string> SulServer = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Contenuto di ogni cartella madre, per percorso; assente = cartella illeggibile.</summary>
        public Dictionary<string, ContenutoCartellaMadre> Cartelle = new(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\LD\ETR700 117"] = new(["SR1247654 LOG ETR700 117 SW 050326 Rossi", "SR1247654 DUMP ETR700 117 SW 050326 Rossi"],
                ["FL SR1247654 ETR700 117 IMC AV Milano 050326 Rossi.pdf", "info_ticket.json", "SR1247654 LOG ETR700 117 SW 050326 Rossi.zip"]),
            [@"C:\LD\ETR1000 56"] = new(["SR7654321 LOG ETR1000 1056 SW 140326 Rossi"], []),
            [@"C:\LD\ETR500 23"] = new(["SR1111111 LOG ETR500 23 SW 200226 Rossi"], ["scansione.pdf"]),
        };

        public int LettureCartelle;
        public readonly Queue<Action> Dispatcher = new();
        public readonly EventBus Bus = new(azione => azione());
        public readonly RegistroAttivita Registro;
        public readonly PanoramicaViewModel Vm;

        public PanoramicaDiProva()
        {
            Registro = new RegistroAttivita(Bus, () => Adesso);
            var sorgente = new SorgentePanoramica
            {
                Adesso = () => Adesso,
                Profilo = () => Profilo,
                Turno = () => "Turno mattino · 06–14",
                LogDumpNonRaggiungibile = () => LogDumpNonRaggiungibile,
                Interventi = () => Interventi.ToList(),
                Verifiche = () => Verifiche.ToList(),
                VerificheNuove = () => VerificheNuove,
                ConsegneDaAggiornare = () => ConsegneDaAggiornare,
                Tabulato = () => Tabulato,
                ReteConfigurata = () => ReteConfigurata,
                LeggiCartella = percorso =>
                {
                    LettureCartelle++;
                    return Cartelle.GetValueOrDefault(percorso);
                },
                ZipSulServer = () => SulServer,
            };
            Vm = new PanoramicaViewModel(sorgente, Registro, Bus, Dispatcher.Enqueue, azione =>
            {
                azione();
                return Task.CompletedTask;
            });
        }

        /// <summary>Fa girare il dispatcher finto finché ha lavoro; restituisce quante azioni ha eseguito.</summary>
        public int Gira()
        {
            int eseguite = 0;
            while (Dispatcher.TryDequeue(out var azione))
            {
                azione();
                eseguite++;
            }
            return eseguite;
        }

        /// <summary>A video e aggiornata.</summary>
        public PanoramicaViewModel Mostrata()
        {
            Vm.InVista = true;
            Gira();
            return Vm;
        }
    }
}
