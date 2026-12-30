using System;
using System.Windows;
using System.Windows.Media;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Un campo a video, sopra la pagina del documento: ciò che si scrive qui finisce nello stesso punto del PDF. Dal thread UI.</summary>
    public sealed class CampoViewModel : ViewModelBase
    {
        private readonly IDocumento _documento;
        private readonly Action _modificato;

        /// <param name="profilo">Chi compila, per i campi <see cref="CampoDocumento.DalProfilo"/>.</param>
        public CampoViewModel(IDocumento documento, CampoDocumento campo, ProfiloFiorenza profilo, Action modificato)
        {
            _documento = documento;
            Campo = campo;
            _modificato = modificato;
            Partenza = _valore = campo.Partenza(profilo);
            Misura();
        }

        public CampoDocumento Campo { get; }

        /// <summary>Si scrive solo scegliendo un apparato dal catalogo, nel riquadro sopra la pagina.</summary>
        public bool DalCatalogo { get; init; }

        private bool _daiDati;
        /// <summary>Viene dal catalogo, ma si sceglie nei «Dati» dell'intervento: sopra la pagina non c'è il riquadro.</summary>
        public bool DaiDati { get => _daiDati; set { if (SetProperty(ref _daiDati, value)) AggiornaSuggerimento(); } }

        public double X => Campo.Riquadro.X;
        public double Y => Campo.Riquadro.Y;
        public double Larghezza => Campo.Riquadro.Width;
        public double Altezza => Campo.Riquadro.Height;

        public FontFamily Carattere => new(Campo.Carattere);
        public FontWeight Peso => Campo.Grassetto ? FontWeights.Bold : FontWeights.Normal;

        private TextWrapping _aCapo;
        /// <summary>Come nel PDF: un testo lungo va a capo anche dove il modello non lo farebbe.</summary>
        public TextWrapping ACapo { get => _aCapo; private set => SetProperty(ref _aCapo, value); }

        public bool PiuRighe => Campo.Tipo == TipoCampo.TestoLungo;

        public TextAlignment Allineamento => Campo.Orizzontale switch
        {
            HorizontalAlignment.Center => TextAlignment.Center,
            HorizontalAlignment.Right => TextAlignment.Right,
            _ => TextAlignment.Left,
        };

        private string _valore;
        public string Valore
        {
            get => _valore;
            set
            {
                if (!SetProperty(ref _valore, value ?? string.Empty)) return;
                OnPropertyChanged(nameof(Spuntata));
                DaCorreggere = false;
                Misura();
                _modificato();
            }
        }

        /// <summary>Lo stesso valore, per le caselle.</summary>
        public bool Spuntata
        {
            get => Valore.Length > 0;
            set => Valore = value ? CampoDocumento.Spuntata : string.Empty;
        }

        /// <summary>Come il campo si presenta da solo: ciò che è scritto nel modello o, dove è previsto, il tecnico del profilo.</summary>
        public string Partenza { get; private set; }

        /// <summary>Diverso da come si presenta da solo: l'ha scritto chi compila.</summary>
        public bool Modificato => !string.Equals(Valore.ReplaceLineEndings("\n").Trim(), Partenza.Trim(), StringComparison.Ordinal);

        /// <summary>Il profilo è cambiato: il campo lo segue, a meno che chi compila non ci abbia scritto altro (es. il nome di un collega).</summary>
        public void SeguiProfilo(ProfiloFiorenza profilo)
        {
            bool segue = !Modificato || Valore.Trim().Length == 0;
            Partenza = Campo.Partenza(profilo);
            if (segue) Valore = Partenza;
        }

        /// <summary>
        /// Chi compila è passato ad altro: il campo mostra il testo come sarà nel documento, es. la data per esteso. Se non si capisce resta
        /// com'è, segnato da correggere.
        /// </summary>
        public void Lasciato()
        {
            if (_documento.Riscrivi(Campo, Valore) is { } riscritto) Valore = riscritto;
            else DaCorreggere = true;
        }

        private double _corpo;
        public double Corpo { get => _corpo; private set => SetProperty(ref _corpo, value); }

        private bool _troppoLungo;
        /// <summary>Il testo scritto finora non sta nel riquadro.</summary>
        public bool TroppoLungo
        {
            get => _troppoLungo;
            private set { if (SetProperty(ref _troppoLungo, value)) AggiornaSuggerimento(); }
        }

        private bool _daCorreggere;
        /// <summary>L'ultima generazione si è fermata qui.</summary>
        public bool DaCorreggere
        {
            get => _daCorreggere;
            set { if (SetProperty(ref _daCorreggere, value)) AggiornaSuggerimento(); }
        }

        public bool InErrore => TroppoLungo || DaCorreggere;

        public string Suggerimento => TroppoLungo ? $"{Campo.Etichetta}: il testo non sta nel riquadro"
            : DaCorreggere ? $"{Campo.Etichetta}: da correggere{(Campo.Aiuto.Length > 0 ? $", {Campo.Aiuto}" : string.Empty)}"
            : DaiDati ? $"{Campo.Etichetta}: si sceglie nei «Dati» dell'intervento"
            : DalCatalogo ? $"{Campo.Etichetta}: si sceglie dal catalogo in «Sostituzione componenti», qui sopra"
            : Campo.DalProfilo is not null ? $"{Campo.Etichetta} (dal tuo profilo, puoi cambiarlo)"
            : Campo.Aiuto.Length > 0 ? $"{Campo.Etichetta}: {Campo.Aiuto}"
            : Campo.Etichetta;

        private void AggiornaSuggerimento()
        {
            OnPropertyChanged(nameof(InErrore));
            OnPropertyChanged(nameof(Suggerimento));
        }

        private void Misura()
        {
            double? corpo = Campo.Scritto ? _documento.Corpo(Campo, Valore) : Campo.Corpo;
            TroppoLungo = corpo is null;
            Corpo = corpo ?? Campo.Corpo;
            ACapo = _documento.ACapo(Campo, Valore) ? TextWrapping.Wrap : TextWrapping.NoWrap;
        }
    }
}
