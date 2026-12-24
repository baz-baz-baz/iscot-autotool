using System;
using System.Windows.Controls;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Strumentazioni
{
    /// <summary>
    /// Sviluppo › Strumentazioni di IMC AV Milano. <see cref="IDisposable"/> perché il suo ViewModel ascolta il bus: la rilascia la pagina Sviluppo.
    /// </summary>
    public partial class StrumentazioniView : UserControl, IDisposable
    {
        private readonly StrumentazioniViewModel _vm = new(ArchivioStrumenti.DiMilano(), StatoDatiCondivisi.Predefinito, BusApplicazione.Predefinito,
            AnomalieMilano.Registra, DialoghiStrumenti.DiWindows());

        public StrumentazioniView()
        {
            InitializeComponent();
            DataContext = _vm;
            // Mentre la scheda era altrove può essere passato un giorno: le scadenze si ricalcolano quando torna a video.
            IsVisibleChanged += (_, e) => { if (e.NewValue is true) _vm.Rileggi(); };
        }

        /// <summary>C'è uno strumento aperto con dati non salvati.</summary>
        internal bool Modificato => _vm.Modificato;

        public void Dispose() => _vm.Dispose();
    }
}
