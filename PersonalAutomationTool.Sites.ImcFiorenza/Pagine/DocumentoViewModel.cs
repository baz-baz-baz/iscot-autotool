using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Ciò che la pagina di un documento chiede a Windows. A parte, così i test provano tutto il giro senza finestre.</summary>
    /// <param name="Conferma">Una domanda Sì/No; vero per Sì.</param>
    /// <param name="ScegliFile">Dal nome proposto, l'estensione e la cartella iniziale al file scelto; null se l'utente annulla.</param>
    /// <param name="Apri">Apre un file con il programma predefinito; null se si è aperto, altrimenti il motivo.</param>
    internal sealed record DialoghiDocumento(Func<string, string, bool> Conferma, Func<string, string, string, string?> ScegliFile, Func<string, string?> Apri)
    {
        public static DialoghiDocumento DiWindows() => new(
            Conferma: (titolo, domanda) => MessageBox.Show(domanda, titolo, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes,
            ScegliFile: (nome, estensione, cartella) =>
            {
                var dialogo = new Microsoft.Win32.SaveFileDialog
                {
                    FileName = nome + estensione,
                    DefaultExt = estensione,
                    AddExtension = true,
                    OverwritePrompt = true,
                    Filter = estensione switch
                    {
                        ".pdf" => "Documento PDF (*.pdf)|*.pdf",
                        ".xlsm" => "Excel con macro (*.xlsm)|*.xlsm",
                        _ => $"Excel (*{estensione})|*{estensione}",
                    },
                    InitialDirectory = cartella,
                };
                bool? scelta = Application.Current?.MainWindow is { } finestra ? dialogo.ShowDialog(finestra) : dialogo.ShowDialog();
                return scelta == true ? dialogo.FileName : null;
            },
            Apri: file =>
            {
                try
                {
                    using var processo = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
                    return null;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
                {
                    return ex.Message;
                }
            });
    }

    /// <summary>Un documento di un intervento, aperto nella sua pagina per correggerlo a mano.</summary>
    /// <param name="Nome">Es. «Report Cab1 · ETR522-017 · SR1250031».</param>
    /// <param name="Dati">I campi compilati dall'intervento.</param>
    /// <param name="Correzioni">Quelli che il tecnico aveva già cambiato a mano.</param>
    /// <param name="File">Dove si salva; con due cabine, il primo dei due.</param>
    /// <param name="Intoccabili">Perché i file che ci sono già non vanno sostituiti senza chiedere, una frase per file; vuoto se si può. Tocca il disco: fuori dal thread UI.</param>
    /// <param name="Salva">Scrive il PDF e ricorda le correzioni; l'ultima lista è ciò che il tecnico ha accettato di sostituire. Tocca il disco: fuori dal thread UI.</param>
    /// <param name="Torna">Riapre l'intervento.</param>
    public sealed record CollegamentoDocumento(string Nome, IReadOnlyDictionary<string, string> Dati, IReadOnlyDictionary<string, string> Correzioni, string File,
                                               Func<IReadOnlyList<string>> Intoccabili, Action<DocumentoGenerato, IReadOnlyDictionary<string, string>, IReadOnlyList<string>> Salva, Action Torna)
    {
        /// <summary>L'intervento è di chi usa il programma. Quello di un altro non prende mai il suo CID né la sua firma.</summary>
        public Func<bool> Proprio { get; init; } = () => true;

        /// <summary>
        /// Lo stesso documento com'è l'intervento adesso: i «Dati» possono cambiare mentre la pagina è da parte, e anche salvando da qui, perché un apparato scelto
        /// nella pagina vale anche per la mail. Null se l'intervento non è più nell'elenco, o se quel documento non gli serve più.
        /// </summary>
        public required Func<CollegamentoDocumento?> DiAdesso { get; init; }

        /// <param name="torna">Riapre l'intervento.</param>
        internal static CollegamentoDocumento Di(CatenaIntervento catena, ArchivioInterventi archivio, ProfiloFiorenza profilo, CartellaWork work, Intervento intervento, DocumentoPrevisto documento, Action torna) => new(
            $"{documento.Nome} · {string.Join(" e ", intervento.Lavori.Select(l => $"SR{l.Ticket}"))}", documento.Dati, DocumentiIntervento.Correzioni(intervento, documento), Path.Combine(work.Percorso, documento.File[0]),
            Intoccabili: () => catena.Intoccabili(intervento.Id, documento),
            Salva: (generato, correzioni, accettati) => catena.Correggi(intervento.Id, documento, generato, correzioni, accettati),
            Torna: torna)
        {
            Proprio = () => DocumentiIntervento.Suo(archivio.Trova(intervento.Id) ?? intervento, profilo),
            DiAdesso = () => archivio.Trova(intervento.Id) is { } adesso && DocumentiIntervento.Previsti(adesso, profilo).FirstOrDefault(d => d.Chiave == documento.Chiave) is { } suo
                ? Di(catena, archivio, profilo, work, adesso, suo, torna) : null,
        };

        internal bool Uguale(CollegamentoDocumento altro) => File == altro.File && DocumentiIntervento.StessiDati(Dati, altro.Dati) && DocumentiIntervento.StessiDati(Correzioni, altro.Correzioni);
    }

    /// <summary>
    /// La pagina in cui si compila un documento (<see cref="IDocumento"/>): mostra la pagina vera del modello con i campi sopra, e ne
    /// ricava il PDF. Vive quanto l'attivazione del sito, così cambiando pagina non si perde ciò che si è scritto. Dal thread UI;
    /// letture, Excel e disegno avvengono fuori.
    ///
    /// <para>
    /// Da sola, parte dal modulo com'è nel modello e chiede dove salvare. Collegata a un intervento (<see cref="CollegaAsync"/>), parte dai suoi
    /// dati, salva nella cartella del treno e gli restituisce ciò che si è corretto.
    /// </para>
    /// </summary>
    public sealed class DocumentoViewModel : ViewModelBase
    {
        private readonly IDocumento _documento;
        private readonly CartellaWork _work;
        private readonly ProfiloFiorenza _profilo;
        private readonly Func<string, IDisposable> _iniziaOperazione;
        private readonly Action<string, Exception?> _anomalia;
        private readonly DialoghiDocumento _dialoghi;
        private readonly CancellationTokenSource _arresto = new();

        private ModelloAperto? _modello;
        private Task _lavoro = Task.CompletedTask;
        private string? _ultimoFile;
        private bool _daSalvare;
        private CollegamentoDocumento? _collegamento;

        /// <summary>I valori con cui il collegamento ha riempito i campi; null finché non li ha riempiti.</summary>
        private Dictionary<string, string>? _collegati;

        /// <param name="profilo">Il tecnico che compila: riempie i campi <see cref="CampoDocumento.DalProfilo"/>. Seguito fino a <see cref="FermaAsync"/>.</param>
        /// <param name="iniziaOperazione">Segna una generazione in corso: finché dura, il cantiere non si può lasciare.</param>
        /// <param name="cataloghi">Gli apparati di una famiglia di treni; null se non c'è ancora.</param>
        public DocumentoViewModel(IDocumento documento, CartellaWork work, ProfiloFiorenza profilo, Func<string, IDisposable> iniziaOperazione,
                                  Action<string, Exception?> anomalia, Func<FamigliaTreni, CatalogoComponenti?> cataloghi)
            : this(documento, work, profilo, iniziaOperazione, anomalia, DialoghiDocumento.DiWindows(), cataloghi)
        {
        }

        internal DocumentoViewModel(IDocumento documento, CartellaWork work, ProfiloFiorenza profilo, Func<string, IDisposable> iniziaOperazione,
                                    Action<string, Exception?> anomalia, DialoghiDocumento dialoghi, Func<FamigliaTreni, CatalogoComponenti?> cataloghi)
        {
            _documento = documento ?? throw new ArgumentNullException(nameof(documento));
            _work = work ?? throw new ArgumentNullException(nameof(work));
            _profilo = profilo ?? throw new ArgumentNullException(nameof(profilo));
            _iniziaOperazione = iniziaOperazione ?? throw new ArgumentNullException(nameof(iniziaOperazione));
            _anomalia = anomalia ?? throw new ArgumentNullException(nameof(anomalia));
            _dialoghi = dialoghi ?? throw new ArgumentNullException(nameof(dialoghi));
            ArgumentNullException.ThrowIfNull(cataloghi);
            if (documento.Componenti is { } dove)
                Apparati = new ApparatiDocumentoViewModel(dove, cataloghi, id => Campi.FirstOrDefault(c => c.Campo.Id == id), domanda => _dialoghi.Conferma(Titolo, domanda));

            RicaricaCommand = new RelayCommand(_ => _ = RicaricaAsync(), _ => !InCorso);
            GeneraPdfCommand = new RelayCommand(_ => _ = GeneraAsync(".pdf"), _ => Pronto && !InCorso);
            SalvaExcelCommand = new RelayCommand(_ => _ = GeneraAsync(_documento.EstensioneExcel!), _ => Pronto && !InCorso && HaExcel);
            SvuotaCommand = new RelayCommand(_ => Svuota(), _ => Pronto && !InCorso);
            ApriFileCommand = new RelayCommand(_ => ApriFile(), _ => _ultimoFile is not null);
            TornaCommand = new RelayCommand(_ => _collegamento?.Torna());
            ScollegaCommand = new RelayCommand(_ => Scollega(), _ => !InCorso);
            _profilo.PropertyChanged += OnProfiloCambiato;
        }

        /// <summary>Perché un modulo per conto suo non può prendere il posto di quel file: è il documento di un intervento. Null se può.</summary>
        internal Func<string, string?> DocumentoDi { get; set; } = _ => null;

        public ICommand RicaricaCommand { get; }
        public ICommand GeneraPdfCommand { get; }
        public ICommand SalvaExcelCommand { get; }
        public ICommand SvuotaCommand { get; }
        public ICommand ApriFileCommand { get; }

        /// <summary>Riapre l'intervento a cui la pagina è collegata.</summary>
        public ICommand TornaCommand { get; }

        /// <summary>Torna al modulo pulito, da compilare per conto suo.</summary>
        public ICommand ScollegaCommand { get; }

        public string Titolo => _documento.Titolo;

        public bool HaExcel => _documento.EstensioneExcel is not null;

        public IReadOnlyList<CampoViewModel> Campi { get; private set; } = [];

        /// <summary>«Sostituzione componenti»; null se il documento non parla di apparati.</summary>
        public ApparatiDocumentoViewModel? Apparati { get; }

        /// <summary>Il riquadro si vede solo sopra una pagina aperta, e se gli apparati non sono già scelti nei «Dati» di un intervento.</summary>
        public bool HaApparati => Apparati is not null && Pronto && !ApparatiDaiDati;

        private bool ApparatiDaiDati => Collegato && _documento.Componenti is { DaiDati: true };

        private void AllineaApparati()
        {
            foreach (var campo in Campi) campo.DaiDati = campo.DalCatalogo && ApparatiDaiDati;
            OnPropertyChanged(nameof(HaApparati));
        }

        public BitmapSource? Pagina => _modello?.Pagina;
        public double LarghezzaPagina => _modello?.Formato.Width ?? 0;
        public double AltezzaPagina => _modello?.Formato.Height ?? 0;

        /// <summary>Il modello è aperto e si può compilare.</summary>
        public bool Pronto => _modello is not null;

        public string Sottotitolo => _modello is null ? "Il modello si legge dalla cartella Blueprints" : $"Modello: {Path.GetFileName(_modello.File)}";

        /// <summary>L'intervento a cui appartiene ciò che si sta compilando; vuoto se il documento è per conto suo.</summary>
        public string Collegamento => _collegamento?.Nome ?? string.Empty;
        public bool Collegato => _collegamento is not null;
        public string TestoGeneraPdf => Collegato ? "Salva nell'intervento" : "Genera PDF…";

        private bool _inCorso;
        public bool InCorso { get => _inCorso; private set { if (SetProperty(ref _inCorso, value)) CommandManager.InvalidateRequerySuggested(); } }

        private string _avanzamento = string.Empty;
        public string Avanzamento { get => _avanzamento; private set => SetProperty(ref _avanzamento, value); }

        private string _messaggio = string.Empty;
        /// <summary>L'esito dell'ultima azione o il motivo per cui il modello non si apre; vuoto per nessuno.</summary>
        public string Messaggio { get => _messaggio; private set { if (SetProperty(ref _messaggio, value)) OnPropertyChanged(nameof(HaMessaggio)); } }
        public bool HaMessaggio => Messaggio.Length > 0;

        private bool _errore;
        public bool Errore { get => _errore; private set => SetProperty(ref _errore, value); }

        private bool _fileApribile;
        /// <summary>L'ultimo messaggio riguarda un file salvato: accanto compare «Apri».</summary>
        public bool FileApribile { get => _fileApribile; private set => SetProperty(ref _fileApribile, value); }

        private bool _daRicaricare;
        /// <summary>Il modello manca o è cambiato: accanto al messaggio compare «Riprova».</summary>
        public bool DaRicaricare { get => _daRicaricare; private set => SetProperty(ref _daRicaricare, value); }

        /// <summary>Le voci scelte che nel PDF si leggeranno solo in parte, e ciò che manca nel riquadro «Timbro e Firma»; vuoto se nulla.</summary>
        public string Avvisi => string.Join(" ", Campi.Select(c => _documento.Avviso(c.Campo, c.Valore)).Append(AvvisoTimbro).Where(a => a is not null));
        public bool HaAvvisi => Avvisi.Length > 0;

        /// <summary>CID e firma che entreranno nel documento.</summary>
        private TimbroIscot Timbro => _documento.ConTimbro && _collegamento?.Proprio() != false ? _profilo.Timbro : TimbroIscot.Vuoto;

        private string? _problemaTimbro;

        private string? AvvisoTimbro => !Pronto || !_documento.ConTimbro ? null
            : _collegamento?.Proprio() == false ? (_profilo.Timbro.Assente ? null : "L'intervento è di un altro tecnico: il tuo CID e la tua firma non vengono inseriti.")
            : _problemaTimbro ?? _profilo.Timbro.Avviso;

        /// <summary>CID e firma com'usciranno, da mostrare sulla pagina; null se non ce ne sono.</summary>
        public PosaTimbro? AnteprimaTimbro { get; private set; }

        private void AllineaTimbro()
        {
            (AnteprimaTimbro, _problemaTimbro) = (null, null);
            if (_modello is { } modello && Timbro is { Assente: false } timbro)
            {
                try { AnteprimaTimbro = FirmaIscot.Disponi(modello, timbro); }
                catch (DocumentoException ex) { _problemaTimbro = ex.Message; }
            }
            foreach (string proprieta in new[] { nameof(AnteprimaTimbro), nameof(Avvisi), nameof(HaAvvisi) }) OnPropertyChanged(proprieta);
        }

        /// <summary>Ciò che andrebbe perso lasciando il sito, o null.</summary>
        public string? ModificheNonSalvate => _daSalvare ? $"dati non salvati nel documento «{Titolo}»" : null;

        /// <summary>La pagina è a video: la prima volta apre il modello, poi si accorge se è cambiato, o se è cambiato l'intervento.</summary>
        public Task MostrataAsync()
        {
            if (InCorso || _arresto.IsCancellationRequested) return Task.CompletedTask;
            SegueIntervento();
            return _modello is null ? RicaricaAsync() : _lavoro = VerificaModelloAsync();
        }

        /// <summary>Apre il modello; i campi già compilati restano compilati.</summary>
        public Task RicaricaAsync() => InCorso || _arresto.IsCancellationRequested ? _lavoro : _lavoro = EseguiAsync("Preparo il modulo…", async () =>
        {
            var modello = await _documento.ApriAsync(_work.Blueprints, _arresto.Token);
            var scritti = Campi.Where(c => c.Modificato).ToDictionary(c => c.Campo.Id, c => c.Valore);
            _modello = modello;
            Campi = [.. modello.Campi.Select(c => new CampoViewModel(_documento, c, _profilo, OnCampoModificato) { DalCatalogo = Apparati?.DalCatalogo(c.Id) == true })];
            foreach (var campo in Campi)
                if (scritti.TryGetValue(campo.Campo.Id, out var valore) && (campo.Campo.Tipo != TipoCampo.Scelta || campo.Campo.Scelte.Contains(valore))) campo.Valore = valore;
            foreach (string proprieta in new[] { nameof(Campi), nameof(Pagina), nameof(LarghezzaPagina), nameof(AltezzaPagina), nameof(Pronto), nameof(Sottotitolo), nameof(Avvisi), nameof(HaAvvisi) })
                OnPropertyChanged(proprieta);
            AllineaApparati();
            AllineaTimbro();
            if (_collegamento is { } collegamento && _collegati is null)
            {
                _collegamento = collegamento.DiAdesso() ?? collegamento;
                RiempiDaIntervento();
            }
            else Apparati?.Allinea();
        }, ricaricaSeErrore: true);

        /// <summary>Chi compila è passato da un campo a un altro.</summary>
        public void Lasciato(CampoViewModel campo)
        {
            ArgumentNullException.ThrowIfNull(campo);
            campo.Lasciato();
            if (Apparati?.Treno(campo.Campo.Id) == true) Apparati.TrenoScritto();
        }

        /// <summary>Un catalogo è cambiato: i campi di ricerca usano quello nuovo.</summary>
        internal void RileggiCataloghi()
        {
            if (Pronto) Apparati?.RileggiCataloghi();
        }

        /// <summary>
        /// Riempie la pagina con i dati di un intervento. Ciò che c'era e non è stato salvato si perde solo con il permesso di chi lo ha scritto.
        /// </summary>
        /// <returns>Falso se si è preferito tenere ciò che c'era, o se la pagina sta lavorando.</returns>
        public async Task<bool> CollegaAsync(CollegamentoDocumento collegamento)
        {
            ArgumentNullException.ThrowIfNull(collegamento);
            if (InCorso || _arresto.IsCancellationRequested) return false;
            if (_daSalvare && !_dialoghi.Conferma(Titolo, $"In questa pagina ci sono dati non salvati{(Collegato ? $" ({Collegamento})" : string.Empty)}. Sostituirli con quelli di «{collegamento.Nome}»?")) return false;

            Cambia(collegamento);
            if (_modello is null) await RicaricaAsync();
            else RiempiDaIntervento();
            return true;
        }

        private void Scollega()
        {
            if (_daSalvare && !_dialoghi.Conferma(Titolo, "Le correzioni non salvate andranno perse. Continuare con un modulo pulito?")) return;
            Cambia(null);
            foreach (var campo in Campi) campo.Valore = campo.Partenza;
            Apparati?.Allinea();
            _daSalvare = false;
        }

        private void Cambia(CollegamentoDocumento? collegamento)
        {
            _collegamento = collegamento;
            _collegati = null;
            _ultimoFile = null;
            FileApribile = false;
            Mostra(string.Empty, errore: false);
            foreach (string proprieta in new[] { nameof(Collegamento), nameof(Collegato), nameof(TestoGeneraPdf) }) OnPropertyChanged(proprieta);
            AllineaApparati();
            AllineaTimbro();
        }

        private void RiempiDaIntervento()
        {
            foreach (var campo in Campi)
            {
                campo.DaCorreggere = false;
                // Un apparato che si sceglie nei «Dati» è sempre quello: una vecchia correzione qui non si potrebbe più togliere.
                campo.Valore = !campo.DaiDati && _collegamento!.Correzioni.TryGetValue(campo.Campo.Id, out var corretto) && DocumentiIntervento.Ammesso(campo.Campo, corretto)
                    ? corretto : DallIntervento(campo);
            }
            _collegati = Campi.ToDictionary(c => c.Campo.Id, c => c.Valore);
            Apparati?.Allinea();
            _daSalvare = false;
        }

        /// <summary>
        /// Allinea la pagina all'intervento com'è adesso: salvata con i «Dati» di prima, darebbe un documento vecchio che passa per aggiornato. Ciò che si è scritto qui e
        /// non si è ancora salvato resta. Se l'intervento non c'è più, la pagina torna per conto suo.
        /// </summary>
        /// <returns>Falso se è cambiato qualcosa, che il tecnico deve guardare prima di salvare.</returns>
        private bool SegueIntervento()
        {
            if (_collegamento is not { } prima || _collegati is not { } collegati) return true;
            var adesso = prima.DiAdesso();
            if (adesso?.Uguale(prima) == true) return true;

            var scritti = Campi.Where(c => !Uguali(c, c.Valore, collegati[c.Campo.Id])).ToDictionary(c => c.Campo.Id, c => c.Valore);
            string restano = scritti.Count == 0 ? string.Empty : " Ciò che avevi scritto e non salvato è ancora qui.";
            if (adesso is null)
            {
                Cambia(null);
                foreach (var campo in Campi) if (scritti.Count == 0) campo.Valore = campo.Partenza;
                Apparati?.Allinea();
                _daSalvare = scritti.Count > 0;
                Mostra($"«{prima.Nome}» non è più fra i documenti da fare: il modulo adesso è per conto suo.{restano}", errore: false);
                return false;
            }
            _collegamento = adesso;
            OnPropertyChanged(nameof(Collegamento));
            RiempiDaIntervento();
            foreach (var campo in Campi) if (!campo.DaiDati && scritti.TryGetValue(campo.Campo.Id, out string? valore)) campo.Valore = valore;
            FileApribile = false;
            Mostra($"L'intervento è cambiato, e la pagina adesso ha i suoi dati nuovi.{restano} Controlla prima di salvare.", errore: false);
            return false;
        }

        /// <summary>
        /// Nel documento si leggerebbero uguali: passando da un campo la data si riscrive per esteso, e non è una correzione.
        /// </summary>
        private bool Uguali(CampoViewModel campo, string a, string b)
        {
            string Letto(string valore) => (_documento.Riscrivi(campo.Campo, valore) ?? valore).ReplaceLineEndings("\n").Trim();
            return a == b || Letto(a) == Letto(b);
        }

        /// <summary>Il valore di un campo senza correzioni: quello dell'intervento o, se non lo dice, quello del modello.</summary>
        private string DallIntervento(CampoViewModel campo) =>
            _collegamento!.Dati.TryGetValue(campo.Campo.Id, out var valore) && DocumentiIntervento.Ammesso(campo.Campo, valore) ? valore : campo.Partenza;

        /// <summary>
        /// Chiede dove salvare, genera il documento, lo controlla e solo allora lo scrive. Se qualcosa non va non resta nessun file. Il PDF di un
        /// intervento va da sé nella cartella del treno; se quello che c'è è già firmato, prima si chiede.
        /// </summary>
        internal async Task GeneraAsync(string estensione)
        {
            if (_modello is not { } modello || InCorso || _arresto.IsCancellationRequested || !SegueIntervento()) return;
            Apparati?.TrenoScritto(); // con la tastiera si può arrivare qui senza lasciare il campo
            var valori = Campi.ToDictionary(c => c.Campo.Id, c => c.Valore);
            if (Apparati?.Problema(valori) is { } problema)
            {
                foreach (var campo in Campi) campo.DaCorreggere = problema.Campi.Contains(campo.Campo.Id);
                FileApribile = false;
                Mostra($"Documento non generato. {problema.Motivo}.{(ApparatiDaiDati ? " Gli apparati si scelgono nei «Dati» dell'intervento." : string.Empty)}", errore: true);
                return;
            }

            // Il riquadro di ISCOT non si riconosce: nessuna firma nel posto sbagliato. Il documento può uscire senza, se lo decide il tecnico.
            var timbro = Timbro;
            if (!timbro.Assente && modello.ProblemaTimbro is { } nonRiconosciuto)
            {
                if (!_dialoghi.Conferma(Titolo, $"{nonRiconosciuto} Generare il documento senza CID e firma?")) return;
                timbro = TimbroIscot.Vuoto;
            }

            var collegamento = estensione == ".pdf" ? _collegamento : null;
            var correzioni = collegamento is null ? [] : Campi.Where(c => !Uguali(c, c.Valore, DallIntervento(c))).ToDictionary(c => c.Campo.Id, c => c.Valore);
            // Si riscrivono tutti, uno per cabina: la domanda li nomina tutti.
            IReadOnlyList<string> motivi = collegamento is null ? [] : await Task.Run(collegamento.Intoccabili);
            if (motivi.Count > 0 && !_dialoghi.Conferma(Titolo, $"{string.Join("\n\n", motivi)}{(motivi.Count == 1 ? " Sostituirlo con uno nuovo" : "\n\nSostituirli con quello nuovo")}{(timbro.Firma is null ? ", da firmare di nuovo" : ", con la firma delle Impostazioni")}?")) return;
            if (InCorso) return;

            if ((collegamento?.File ?? _dialoghi.ScegliFile(_documento.NomeProposto(valori), estensione, _work.Percorso)) is not { } file) return;
            if (CartellaWork.ContenutoIn(file, _work.Blueprints))
            {
                Mostra("In Blueprints stanno solo i modelli: scegli un'altra cartella.", errore: true);
                return;
            }
            if (collegamento is null && estensione == ".pdf" && DocumentoDi(file) is { } motivo)
            {
                FileApribile = false;
                Mostra($"Non salvato: «{Path.GetFileName(file)}» {motivo}", errore: true);
                return;
            }

            _lavoro = EseguiAsync(estensione == ".pdf" ? "Genero il PDF e lo confronto con il modello…" : "Compilo il file Excel e lo controllo…", async () =>
            {
                using var operazione = _iniziaOperazione($"generazione del documento «{Titolo}»");
                if (await ModelloCambiatoAsync(modello))
                {
                    DaRicaricare = true;
                    throw new DocumentoException("Il modello in Blueprints è cambiato o non c'è più: premi «Riprova» per usare quello nuovo. Ciò che hai scritto resta.");
                }

                var generato = await _documento.GeneraAsync(modello, valori, timbro, _arresto.Token);
                await Task.Run(() =>
                {
                    if (collegamento is not null) collegamento.Salva(generato, correzioni, motivi);
                    else ScritturaAtomica.Scrivi(file, estensione == ".pdf" ? generato.Pdf : generato.Excel!);
                });
                if (collegamento is not null)
                {
                    _collegati = valori;
                    if (ReferenceEquals(_collegamento, collegamento)) _collegamento = collegamento.DiAdesso() ?? collegamento;
                }

                _ultimoFile = file;
                _daSalvare = false;
                FileApribile = true;
                int vuoti = Campi.Count(c => c.Campo.Scritto && string.IsNullOrWhiteSpace(c.Valore));
                Mostra($"Salvato in {file}{(generato.Timbro.Firma is null ? string.Empty : ", con CID e firma nel riquadro di ISCOT")}. Fuori dai campi compilati è identico al modello." +
                       (vuoti == 0 ? string.Empty : vuoti == 1 ? " Un campo è vuoto." : $" Campi lasciati vuoti: {vuoti}."), errore: false);
            }, ricaricaSeErrore: false);
            await _lavoro;
        }

        /// <summary>Riporta ogni campo a com'era all'apertura, manutentore compreso; per un intervento, ai suoi dati senza correzioni.</summary>
        private void Svuota()
        {
            if (Collegato)
            {
                if (!_dialoghi.Conferma(Titolo, "Togliere le correzioni fatte a mano e tornare ai dati dell'intervento?")) return;
                foreach (var campo in Campi) campo.Valore = DallIntervento(campo);
                Apparati?.Allinea();
                return;
            }
            if (Campi.Any(c => c.Modificato) && !_dialoghi.Conferma(Titolo, "Cancellare ciò che hai scritto e ricominciare da un modulo pulito?")) return;
            foreach (var campo in Campi)
            {
                campo.Valore = campo.Partenza;
                campo.DaCorreggere = false;
            }
            Apparati?.Allinea();
            _daSalvare = false;
            Mostra(string.Empty, errore: false);
            FileApribile = false;
        }

        private void ApriFile()
        {
            if (_ultimoFile is { } file && _dialoghi.Apri(file) is { } motivo) Mostra($"Il file non si apre: {motivo}", errore: true);
        }

        private void OnProfiloCambiato(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ProfiloFiorenza.Timbro)) AllineaTimbro();
            if (e.PropertyName != nameof(ProfiloFiorenza.Manutentore)) return;
            foreach (var campo in Campi) campo.SeguiProfilo(_profilo);
        }

        private void OnCampoModificato()
        {
            _daSalvare = _collegati is { } collegati ? Campi.Any(c => !Uguali(c, c.Valore, collegati[c.Campo.Id])) : Campi.Any(c => c.Modificato);
            OnPropertyChanged(nameof(Avvisi));
            OnPropertyChanged(nameof(HaAvvisi));
        }

        private async Task VerificaModelloAsync()
        {
            if (_modello is not { } modello || !await ModelloCambiatoAsync(modello) || InCorso || _arresto.IsCancellationRequested) return;
            FileApribile = false;
            DaRicaricare = true;
            Mostra("Il modello in Blueprints è cambiato o non c'è più: premi «Riprova» per usare quello nuovo. Ciò che hai scritto resta.", errore: true);
        }

        /// <summary>Il file letto all'apertura non c'è più o ha un altro contenuto. Lo si cerca nella «work» di adesso, che può essere stata spostata.</summary>
        private Task<bool> ModelloCambiatoAsync(ModelloAperto modello)
        {
            string file = Path.Combine(_work.Blueprints, Path.GetFileName(modello.File));
            return Task.Run(() =>
            {
                try
                {
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    return Convert.ToHexString(SHA256.HashData(stream)) != modello.Impronta;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return true;
                }
            });
        }

        /// <summary>Un lavoro alla volta, con la pagina coperta; ogni problema diventa un messaggio.</summary>
        private async Task EseguiAsync(string avanzamento, Func<Task> lavoro, bool ricaricaSeErrore)
        {
            Avanzamento = avanzamento;
            InCorso = true;
            FileApribile = false;
            DaRicaricare = false;
            foreach (var campo in Campi) campo.DaCorreggere = false;
            Mostra(string.Empty, errore: false);
            try
            {
                await lavoro();
            }
            catch (OperationCanceledException) when (_arresto.IsCancellationRequested)
            {
                // Il sito si sta chiudendo: nessuno guarda più questa pagina.
            }
            catch (DocumentoException ex)
            {
                foreach (var campo in Campi) campo.DaCorreggere = ex.Campi.Contains(campo.Campo.Id);
                DaRicaricare |= ricaricaSeErrore;
                if (ex.InnerException is not null) _anomalia($"IMC Fiorenza: {Titolo}", ex);
                Mostra(ex.Message, errore: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DaRicaricare |= ricaricaSeErrore;
                _anomalia($"IMC Fiorenza: {Titolo} non salvato", ex);
                Mostra($"Il documento non è stato salvato: {ErroreDiFile.Spiega(ex)}.", errore: true);
            }
            catch (Exception ex)
            {
                DaRicaricare |= ricaricaSeErrore;
                _anomalia($"IMC Fiorenza: {Titolo}, errore imprevisto", ex);
                Mostra($"Qualcosa non ha funzionato e non è stato salvato nulla: {ex.Message}", errore: true);
            }
            finally
            {
                InCorso = false;
            }
        }

        private void Mostra(string messaggio, bool errore)
        {
            Errore = errore;
            Messaggio = messaggio;
        }

        /// <summary>Interrompe ciò che è in corso, Excel compreso, e lo attende. Lasciando il sito.</summary>
        public async Task FermaAsync()
        {
            _profilo.PropertyChanged -= OnProfiloCambiato;
            _arresto.Cancel();
            await _lavoro;
            _modello = null;
            Campi = [];
        }
    }
}
