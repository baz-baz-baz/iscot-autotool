using System;
using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// «Sostituzione componenti» nella pagina di un documento: gli stessi campi di ricerca dell'intervento (<see cref="SceltaComponenteViewModel"/>), che
    /// scrivono nome e PN nelle celle della pagina. Il catalogo è quello del treno scritto nel documento; se il treno cambia, un apparato che il catalogo
    /// nuovo non ha si toglie solo con il permesso di chi compila, altrimenti torna il treno di prima. Dal thread UI.
    /// </summary>
    public sealed class ApparatiDocumentoViewModel : ViewModelBase
    {
        private readonly ComponentiDocumento _dove;
        private readonly Func<FamigliaTreni, CatalogoComponenti?> _cataloghi;
        private readonly Func<string, CampoViewModel?> _campo;
        private readonly Func<string, bool> _conferma;
        private FamigliaTreni? _famiglia;
        private string _treno = string.Empty;

        /// <param name="campo">Un campo della pagina, per nome; null finché il modello non è aperto.</param>
        /// <param name="conferma">Una domanda Sì/No.</param>
        internal ApparatiDocumentoViewModel(ComponentiDocumento dove, Func<FamigliaTreni, CatalogoComponenti?> cataloghi, Func<string, CampoViewModel?> campo, Func<string, bool> conferma)
        {
            (_dove, _cataloghi, _campo, _conferma) = (dove, cataloghi, campo, conferma);
            Righe =
            [
                .. dove.Righe.Select((r, n) => new SceltaComponenteViewModel(cataloghi, voce => Scrivi(r, voce)) { Titolo = dove.Righe.Count == 1 ? string.Empty : $"Componente {n + 1}" }),
            ];
        }

        /// <summary>Una per apparato, nell'ordine del documento.</summary>
        public IReadOnlyList<SceltaComponenteViewModel> Righe { get; }

        /// <summary>«Catalogo attivo: ETR 521»; senza treno, che cosa manca.</summary>
        public string Catalogo => EtichettaCatalogo(_famiglia, _cataloghi);
        public bool HaCatalogo => _famiglia is { } famiglia && _cataloghi(famiglia) is not null;

        internal static string EtichettaCatalogo(FamigliaTreni? famiglia, Func<FamigliaTreni, CatalogoComponenti?> cataloghi) =>
            famiglia is not { } sua ? "Nessun catalogo: manca il treno" : cataloghi(sua) is null ? $"Catalogo {sua.Nome()} da caricare" : $"Catalogo attivo: {sua.Nome()}";

        /// <summary>Questi campi si scrivono solo scegliendo dal catalogo.</summary>
        internal bool DalCatalogo(string campo) => _dove.Righe.Any(r => campo == r.Nome || campo == r.Pn);

        internal bool Treno(string campo) => campo == _dove.Treno;

        /// <summary>Un catalogo è cambiato. Il treno resta quello accettato: chi lo sta riscrivendo non ha ancora finito.</summary>
        internal void RileggiCataloghi() => Mostra();

        /// <summary>I campi sono stati riempiti dal programma: da un intervento, o dal modello.</summary>
        internal void Allinea()
        {
            _treno = Letto(_dove.Treno);
            _famiglia = Famiglie.Di(_treno);
            Mostra();
        }

        /// <summary>
        /// Chi compila ha finito di scrivere il treno, o sta per generare il documento. Se i treni adesso sono di un'altra famiglia, gli apparati già
        /// scelti si controllano subito.
        /// </summary>
        internal void TrenoScritto()
        {
            string treno = Letto(_dove.Treno);
            if (treno == _treno) return;
            var famiglia = Famiglie.Di(treno);
            if (famiglia is { } nuova && famiglia != _famiglia && _cataloghi(nuova) is { } catalogo)
            {
                var estranei = _dove.Righe.Where(r => (Letto(r.Nome) + Letto(r.Pn)).Length > 0 && catalogo.Trova(Letto(r.Nome), Letto(r.Pn), _dove.Scrivi) is null).ToList();
                if (estranei.Count > 0 && !_conferma($"Il treno adesso è un {nuova.Nome()} e nel suo catalogo non {(estranei.Count == 1 ? "c'è" : "ci sono")}:\n\n" +
                        string.Join("\n", estranei.Select(r => $"• {Letto(r.Nome)} (P/N {Letto(r.Pn)})")) +
                        $"\n\nToglier{(estranei.Count == 1 ? "lo" : "li")} dal documento, con i numeri di serie e la revisione?\n\nCon «No» torna il treno di prima{(_treno.Length == 0 ? string.Empty : $", {_treno}")}."))
                {
                    if (_campo(_dove.Treno) is { } campo) campo.Valore = _treno;
                    return;
                }
                foreach (string campo in estranei.SelectMany(r => r.Tutti)) Scrivi(campo, string.Empty);
            }
            (_treno, _famiglia) = (treno, famiglia);
            Mostra();
        }

        /// <summary>Perché il documento non si può generare, e i campi da correggere; null se gli apparati vanno bene.</summary>
        internal (string Motivo, IReadOnlyList<string> Campi)? Problema(IReadOnlyDictionary<string, string> valori) => _dove.Problema(valori, _cataloghi);

        private void Mostra()
        {
            var catalogo = _famiglia is { } famiglia ? _cataloghi(famiglia) : null;
            foreach (var (riga, scelta) in _dove.Righe.Zip(Righe))
            {
                string nome = Letto(riga.Nome), pn = Letto(riga.Pn);
                // Il foglio di lavoro scrive i nomi in un altro modo: qui si leggono come nel catalogo.
                if (catalogo?.Trova(nome, pn, _dove.Scrivi) is { } voce) (nome, pn) = (voce.Nome, voce.Pn);
                scelta.Mostra(_famiglia, nome, pn);
            }
            OnPropertyChanged(nameof(Catalogo));
            OnPropertyChanged(nameof(HaCatalogo));
        }

        private void Scrivi(RigaApparato riga, VoceComponente? voce)
        {
            Scrivi(riga.Nome, voce is null ? string.Empty : _dove.NomeScritto(voce.Nome));
            Scrivi(riga.Pn, voce?.Pn ?? string.Empty);
            if (riga.PnInstallato is { } installato) Scrivi(installato, voce?.Pn ?? string.Empty);
            foreach (string campo in riga.DallaTarghetta)
            {
                // Come il foglio: una voce che non è un pezzo ha «###» al posto dei seriali, e un pezzo non ce l'ha mai.
                if (voce is null || voce.Speciale) Scrivi(campo, voce?.Pn ?? string.Empty);
                else if (Letto(campo) == VoceComponente.SenzaCodice) Scrivi(campo, string.Empty);
            }
        }

        private void Scrivi(string campo, string valore)
        {
            if (_campo(campo) is { } suo) suo.Valore = valore;
        }

        private string Letto(string campo) => (_campo(campo)?.Valore ?? string.Empty).Trim();
    }
}
