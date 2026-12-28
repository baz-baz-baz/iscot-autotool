using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Sites.ImcFiorenza.ReportInterventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Rete;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Componenti;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Posta;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Rete;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>Un documento che si «stampa» in testo: una riga per campo compilato. Senza Excel e senza modelli.</summary>
    internal sealed class DocumentoDiTesto(string titolo) : IDocumento
    {
        public int Generazioni { get; private set; }
        public Exception? Errore { get; set; }

        /// <summary>Come un PDF vero: dentro ha l'ora in cui è nato, e rifatto con gli stessi dati non è mai uguale.</summary>
        public bool MaiUguale { get; set; }

        /// <summary>Che cosa succede mentre Excel compila.</summary>
        public Action? Intanto { get; set; }
        public string Titolo => titolo;
        public bool ConTimbro => titolo is "report" or "ddc";

        /// <summary>Il riquadro di ISCOT non si riconosce più: il motivo.</summary>
        public string? ProblemaTimbro { get; set; }
        public string? EstensioneExcel => null;

        public Task<ModelloAperto> ApriAsync(string blueprints, CancellationToken annullamento)
        {
            var pagina = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr32, null, new byte[4], 4);
            pagina.Freeze();
            string[] campi = titolo switch
            {
                "report" => ["J2", "D10", "H13", "B21", "B28", "D13", "B49", "G45", "B40", "D40", "F40", "H40", "J40", "L40"],
                "ddc" => ["convoglio", "referente", "loco1", "loco2"],
                _ => ["D3", "D5", "E3", "B11", "C11", "D11", "E11", "F11"],
            };
            string file = Path.Combine(blueprints, titolo + ".txt");
            if (!File.Exists(file)) File.WriteAllText(file, titolo);
            byte[] contenuto = File.ReadAllBytes(file);
            return Task.FromResult(new ModelloAperto(file, contenuto, ContenutoLetto.CalcolaImpronta(contenuto), pagina, new Size(1, 1),
            [
                .. campi.Select(c => new CampoDocumento(c, c, TipoCampo.Testo, new Rect(0, 0, 1, 1)) { DalProfilo = c is "D13" or "D5" ? p => p.Manutentore : null, Iniziale = c == "B49" ? "del modello" : "" }),
            ]) { ProblemaTimbro = ProblemaTimbro });
        }

        public Task<DocumentoGenerato> GeneraAsync(ModelloAperto modello, IReadOnlyDictionary<string, string> valori, TimbroIscot timbro, CancellationToken annullamento)
        {
            Generazioni++;
            Intanto?.Invoke();
            if (Errore is not null) throw Errore;
            string iscot = timbro.Assente ? string.Empty : $"\nISCOT={timbro.Cid}{(timbro.Firma is null ? string.Empty : " [firma]")}";
            return Task.FromResult(new DocumentoGenerato(Encoding.UTF8.GetBytes($"{titolo}\n" + (MaiUguale ? $"nato {Generazioni}\n" : string.Empty) + string.Join("\n", valori.Where(v => v.Value.Length > 0).Select(v => $"{v.Key}={v.Value}")) + iscot), null) { Timbro = timbro });
        }

        public double? Corpo(CampoDocumento campo, string testo) => 10;
        public string? Riscrivi(CampoDocumento campo, string testo) => testo;
        public string? Avviso(CampoDocumento campo, string valore) => null;
        public string NomeProposto(IReadOnlyDictionary<string, string> valori) => titolo;
        public ComponentiDocumento? Componenti => titolo switch { "report" => FoglioLavoro.Apparati, "nc" => NcManuale.Apparati, _ => null };
    }

    /// <summary>Tutto ciò che serve a un intervento, in una cartella temporanea: work e archivio veri; server, posta, orologio e documenti finti.</summary>
    internal sealed class CantiereDiProva : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_catena_");

        public CantiereDiProva()
        {
            Bus = new EventBus(azione =>
            {
                if (ThreadPagina is { } pagina && !pagina.CheckAccess()) pagina.BeginInvoke(DispatcherPriority.Send, azione); // la stessa precedenza della prova: si resta in fila
                else azione();
            });
            Work = new CartellaWork(Sito, () => Path.Combine(_radice.FullName, "Desktop"), (_, _) => { });
            Work.Assicura();
            Profilo.Carica(Sito);
            Profilo.Salva("Mario", "Verdi", "98765");
            Archivio = new ArchivioInterventi(Sito, Bus, Anomalia);
            ArchivioRete = new ArchivioRete(Sito);
            Rete = new LogDumpInRete(ArchivioRete, new InvioInRete(Sito, Server.Crea), (_, _) => true);
            Destinatari = new FonteDestinatari(Sito, Anomalia);
            Gestione = new GestioneReport(() => CartellaReport, Work, () => Adesso);
            Catena = new CatenaIntervento(Work, Archivio, Profilo, new Dictionary<string, IDocumento>
            {
                [ImcFiorenzaSiteModule.ChiaveFoglio] = Report, [ImcFiorenzaSiteModule.ChiaveDdc] = Ddc, [ImcFiorenzaSiteModule.ChiaveNc] = Nc,
            }, famiglia => Cataloghi(famiglia), Rete, Destinatari, Posta, () => Adesso, Anomalia);
        }

        public string Sito => Directory.CreateDirectory(Path.Combine(_radice.FullName, "sito")).FullName;

        /// <summary>La cartella SharePoint del Report Interventi: non c'è finché un test non ci mette un report.</summary>
        public string CartellaReport => Path.Combine(_radice.FullName, "SharePoint", "report");
        public GestioneReport Gestione { get; }
        public EventBus Bus { get; }

        /// <summary>Il thread della pagina, se c'è: un avviso pubblicato da un altro ci arriva come nel programma, mai in mezzo a ciò che la pagina sta facendo.</summary>
        public Dispatcher? ThreadPagina { get; set; }
        public CartellaWork Work { get; }
        public ProfiloFiorenza Profilo { get; } = new();
        public ArchivioInterventi Archivio { get; }
        public ArchivioRete ArchivioRete { get; }
        public LogDumpInRete Rete { get; }
        public ServerInMemoria Server { get; } = new();
        public FonteDestinatari Destinatari { get; }
        public PostaFinta Posta { get; } = new();

        /// <summary>I cataloghi degli apparati; un test può toglierli o cambiarli.</summary>
        public Func<FamigliaTreni, CatalogoComponenti?> Cataloghi { get; set; } = CataloghiDiProva.Di;
        public CatenaIntervento Catena { get; }
        public DocumentoDiTesto Report { get; } = new("report");
        public DocumentoDiTesto Ddc { get; } = new("ddc");
        public DocumentoDiTesto Nc { get; } = new("nc");
        public DateTime Adesso { get; set; } = new(2026, 12, 22, 2, 0, 0);
        public List<string> Anomalie { get; } = [];
        public List<string> Avanzamenti { get; } = [];

        public void Anomalia(string contesto, Exception? errore) => Anomalie.Add(contesto);

        public void ConfiguraRete() => ArchivioRete.Salva(new ConfigurazioneRete { Host = "server.example", Utente = "tecnico", Password = "x" });

        /// <summary>Un intervento in archivio, con le sue cartelle su disco.</summary>
        public Intervento Comincia(params string[] cabine)
        {
            var intervento = Archivio.Aggiungi(InterventoDiProva.Crea(cabine));
            InterventoDiProva.SuDisco(intervento, Work.Percorso);
            return intervento;
        }

        public string Treno(Intervento i) => Path.Combine(Work.Percorso, i.CartellaDi(i.Lavori[0]));

        /// <summary>I file, non le cartelle, nella cartella del treno.</summary>
        public string[] File(Intervento i) => [.. Directory.GetFiles(Treno(i)).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];

        /// <summary>Il tecnico firma la dichiarazione: il file cambia.</summary>
        public void Firma(Intervento i, int lavoro = 0) => System.IO.File.AppendAllText(Path.Combine(Treno(i), NomiFiorenza.Ddc(Archivio.Trova(i.Id)!, i.Lavori[lavoro])), "\nfirma");

        public Task<(IReadOnlyList<VoceEsito> Esiti, IReadOnlyList<string> DaFirmare)> PreparaMail(Intervento i) => Catena.DocumentiEMailAsync(i.Id, Avanzamenti.Add, CancellationToken.None);

        public void Dispose()
        {
            Archivio.FermaAsync().Wait(TimeSpan.FromSeconds(5));
            try { _radice.Delete(recursive: true); } catch (IOException) { }
        }
    }
}
