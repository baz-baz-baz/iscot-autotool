using System;
using System.Threading;
using Xunit;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Tests.Core
{
    /// <summary>
    /// Tier 2: <see cref="SingleInstanceGuard"/>, il mutex con nome dietro il pattern istanza singola
    /// (§6.1-vicies-bis di PROJECT_MEMORY.md) e l'evento con nome con cui una seconda istanza sveglia la
    /// prima (§6.1-quadragies-octies). Le due istanze qui sono due guardie nello stesso processo: per il
    /// kernel non fa differenza, gli oggetti con nome sono gli stessi che vedrebbero due processi.
    ///
    /// <para>
    /// <b>Nome di mutex univoco per test, mai quello reale di produzione.</b> Riusare il nome che
    /// <c>App.xaml.cs</c> usa davvero farebbe collidere questi test con un'istanza reale
    /// dell'applicazione eventualmente in esecuzione sulla stessa macchina — un fallimento
    /// intermittente e dipendente dall'ambiente, esattamente la classe di instabilità che il
    /// costruttore <c>internal</c> con nome esplicito esiste per evitare (stesso principio già
    /// applicato a <c>RenamerLog</c>). Ogni test genera il proprio nome con un GUID, così anche
    /// l'esecuzione parallela di più test non collide.
    /// </para>
    ///
    /// <para>
    /// <b>Cosa non è testato qui.</b> Che cosa fa la prima istanza quando riceve il segnale — riaprire la
    /// finestra e portarla in primo piano — parla con Win32 e con il gestore delle finestre reale: stessa
    /// categoria della COM Excel/Outlook già esclusa dai test in questo progetto (Tier 3, non affrontato
    /// — vedi PROJECT_MEMORY.md §6.2). Qui si verifica che il segnale arrivi, una volta e a chi deve.
    /// </para>
    ///
    /// <para>
    /// Collection condivisa con <c>CrashReporterTests</c> e <c>AppWatcherTests</c>: un test qui dirotta
    /// temporaneamente <see cref="CrashReporter.PercorsoLogSostitutivo"/>, che è statico.
    /// </para>
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class SingleInstanceGuardTests
    {
        /// <summary>Attesa massima per un segnale che deve arrivare: larga, il caso normale è sotto il millisecondo.</summary>
        private static readonly TimeSpan AttesaSegnale = TimeSpan.FromSeconds(5);

        /// <summary>Attesa per un segnale che <b>non</b> deve arrivare.</summary>
        private static readonly TimeSpan AttesaAssenzaSegnale = TimeSpan.FromMilliseconds(300);

        private static string NuovoNomeMutex() => @"Local\PatTests_SingleInstance_" + Guid.NewGuid().ToString("N");

        [Fact]
        public void SecondaIstanza_SvegliaLaPrimaInAscolto()
        {
            string nome = NuovoNomeMutex();
            using var prima = new SingleInstanceGuard(nome);
            using var ricevuto = new ManualResetEventSlim();
            prima.ListenForActivationRequests(ricevuto.Set);

            using var seconda = new SingleInstanceGuard(nome);
            seconda.ActivateExistingInstance();

            Assert.True(ricevuto.Wait(AttesaSegnale));
        }

        [Fact]
        public void RichiestaArrivataPrimaDellAscolto_NonVienePersa()
        {
            // Il caso reale: doppio clic sull'icona del Desktop mentre la prima istanza è ancora sullo
            // splash del controllo aggiornamenti, prima di aver creato MainWindow e iniziato ad ascoltare.
            string nome = NuovoNomeMutex();
            using var prima = new SingleInstanceGuard(nome);
            using var seconda = new SingleInstanceGuard(nome);
            seconda.ActivateExistingInstance();

            using var ricevuto = new ManualResetEventSlim();
            prima.ListenForActivationRequests(ricevuto.Set);

            Assert.True(ricevuto.Wait(AttesaSegnale));
        }

        [Fact]
        public void RichiesteSuccessive_VengonoConsegnateTutte()
        {
            // Ogni riapertura dal Desktop deve funzionare, non solo la prima: l'ascolto resta attivo.
            string nome = NuovoNomeMutex();
            using var prima = new SingleInstanceGuard(nome);
            using var ricevuto = new AutoResetEvent(false);
            prima.ListenForActivationRequests(() => ricevuto.Set());

            for (int i = 0; i < 3; i++)
            {
                using var successiva = new SingleInstanceGuard(nome);
                Assert.False(successiva.IsPrimaryInstance);

                successiva.ActivateExistingInstance();

                Assert.True(ricevuto.WaitOne(AttesaSegnale), $"Richiesta n. {i + 1} non consegnata");
            }
        }

        [Fact]
        public void DopoIlDispose_LaPrimaNonVienePiuSvegliata()
        {
            string nome = NuovoNomeMutex();
            var prima = new SingleInstanceGuard(nome);
            int richieste = 0;
            prima.ListenForActivationRequests(() => Interlocked.Increment(ref richieste));

            // La seconda tiene vivo l'evento anche dopo il Dispose della prima.
            using var seconda = new SingleInstanceGuard(nome);
            prima.Dispose();
            seconda.ActivateExistingInstance();

            Thread.Sleep(AttesaAssenzaSegnale);
            Assert.Equal(0, Volatile.Read(ref richieste));
        }

        [Fact]
        public void EccezioneNelGestore_NonInterrompeLAscolto()
        {
            // Sul thread del pool un'eccezione non gestita terminerebbe il processo: la guardia la
            // intercetta, e la richiesta successiva arriva comunque.
            // Il log degli errori dirottato in %TEMP%: quello reale del tecnico non deve ricevere
            // l'eccezione di prova (motivo della [Collection] sulla classe).
            string logTemporaneo = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"PatTests_crash_{Guid.NewGuid():N}.log");
            CrashReporter.PercorsoLogSostitutivo = logTemporaneo;

            try
            {
                string nome = NuovoNomeMutex();
                using var prima = new SingleInstanceGuard(nome);
                using var ricevuto = new AutoResetEvent(false);
                int richieste = 0;
                prima.ListenForActivationRequests(() =>
                {
                    ricevuto.Set();
                    if (Interlocked.Increment(ref richieste) == 1) throw new InvalidOperationException("prova");
                });

                using var seconda = new SingleInstanceGuard(nome);
                seconda.ActivateExistingInstance();
                Assert.True(ricevuto.WaitOne(AttesaSegnale));

                // Il gestore segnala PRIMA di lanciare: l'anomalia viene scritta subito dopo, su un altro
                // thread. Va attesa qui, non solo per verificarla: ripristinare il percorso del log mentre
                // quella scrittura è ancora in corso la manderebbe nel crash.log reale.
                Assert.True(SpinWait.SpinUntil(() => LogContiene(logTemporaneo, "prova"), AttesaSegnale),
                    "L'eccezione del gestore non è finita nel log degli errori");

                seconda.ActivateExistingInstance();
                Assert.True(ricevuto.WaitOne(AttesaSegnale));
            }
            finally
            {
                CrashReporter.PercorsoLogSostitutivo = null;
                try { System.IO.File.Delete(logTemporaneo); } catch (System.IO.IOException) { }
            }
        }

        private static bool LogContiene(string percorso, string testo)
        {
            try
            {
                return System.IO.File.Exists(percorso) && System.IO.File.ReadAllText(percorso).Contains(testo);
            }
            catch (System.IO.IOException)
            {
                return false; // ancora in scrittura
            }
        }

        [Fact]
        public void ActivateExistingInstance_SullaPrimaria_SollevaInvalidOperation()
        {
            using var prima = new SingleInstanceGuard(NuovoNomeMutex());

            Assert.Throws<InvalidOperationException>(prima.ActivateExistingInstance);
        }

        [Fact]
        public void ListenForActivationRequests_SullaSecondaria_SollevaInvalidOperation()
        {
            string nome = NuovoNomeMutex();
            using var prima = new SingleInstanceGuard(nome);
            using var seconda = new SingleInstanceGuard(nome);

            Assert.Throws<InvalidOperationException>(() => seconda.ListenForActivationRequests(() => { }));
        }

        [Fact]
        public void ListenForActivationRequests_ChiamatoDueVolte_SollevaInvalidOperation()
        {
            using var prima = new SingleInstanceGuard(NuovoNomeMutex());
            prima.ListenForActivationRequests(() => { });

            Assert.Throws<InvalidOperationException>(() => prima.ListenForActivationRequests(() => { }));
        }

        [Fact]
        public void ListenForActivationRequests_DopoIlDispose_SollevaObjectDisposed()
        {
            var prima = new SingleInstanceGuard(NuovoNomeMutex());
            prima.Dispose();

            Assert.Throws<ObjectDisposedException>(() => prima.ListenForActivationRequests(() => { }));
        }

        [Fact]
        public void ActivateExistingInstance_DopoIlDispose_NonSollevaEccezioni()
        {
            string nome = NuovoNomeMutex();
            using var prima = new SingleInstanceGuard(nome);
            var seconda = new SingleInstanceGuard(nome);
            seconda.Dispose();

            var eccezione = Record.Exception(seconda.ActivateExistingInstance);

            Assert.Null(eccezione);
        }

        [Fact]
        public void PrimaIstanza_OttieneIlControlloDelMutex()
        {
            using var guard = new SingleInstanceGuard(NuovoNomeMutex());

            Assert.True(guard.IsPrimaryInstance);
        }

        [Fact]
        public void SecondaIstanza_NonOttieneIlControlloDelMutexGiaPreso()
        {
            string nome = NuovoNomeMutex();
            using var prima = new SingleInstanceGuard(nome);
            using var seconda = new SingleInstanceGuard(nome);

            Assert.True(prima.IsPrimaryInstance);
            Assert.False(seconda.IsPrimaryInstance);
        }

        [Fact]
        public void DopoIlDisposeDellaPrima_UnaNuovaIstanzaPuoDiventarePrimaria()
        {
            string nome = NuovoNomeMutex();
            var prima = new SingleInstanceGuard(nome);
            Assert.True(prima.IsPrimaryInstance);

            prima.Dispose();

            using var seconda = new SingleInstanceGuard(nome);
            Assert.True(seconda.IsPrimaryInstance);
        }

        [Fact]
        public void NomiDiMutexDiversi_SonoIndipendenti()
        {
            using var a = new SingleInstanceGuard(NuovoNomeMutex());
            using var b = new SingleInstanceGuard(NuovoNomeMutex());

            Assert.True(a.IsPrimaryInstance);
            Assert.True(b.IsPrimaryInstance);
        }

        [Fact]
        public void Dispose_ChiamatoPiuVolte_NonSollevaEccezioni()
        {
            var guard = new SingleInstanceGuard(NuovoNomeMutex());

            guard.Dispose();
            var eccezione = Record.Exception(guard.Dispose);

            Assert.Null(eccezione);
        }

        [Fact]
        public void Dispose_SullIstanzaSecondaria_NonSollevaEccezioni()
        {
            // La secondaria non possiede il mutex: Dispose deve limitarsi a rilasciare le risorse
            // senza tentare ReleaseMutex, che solleverebbe se chiamato da chi non lo possiede.
            string nome = NuovoNomeMutex();
            using var prima = new SingleInstanceGuard(nome);
            var seconda = new SingleInstanceGuard(nome);

            var eccezione = Record.Exception(seconda.Dispose);

            Assert.Null(eccezione);
        }
    }
}
