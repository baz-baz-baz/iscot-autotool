using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Rete
{
    /// <summary>
    /// Un piccolo server SFTP vero, solo su questo PC, con quel tanto di SSH che serve alla libreria: un algoritmo per tipo, un canale, i comandi
    /// per guardare e aggiungere un file. Può ammutolirsi in un punto preciso, restando collegato, come un server vero quando si pianta.
    /// </summary>
    internal sealed class ServerSftpDiProva : IDisposable
    {
        private const int Finestra = 1 << 21;
        private readonly TcpListener _ascolto = new(Dns.GetHostAddresses("localhost")[0], 0);
        private readonly ConcurrentBag<TcpClient> _clienti = [];
        private readonly ManualResetEventSlim _fine = new();

        public ServerSftpDiProva()
        {
            _ascolto.Start();
            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        var cliente = _ascolto.AcceptTcpClient();
                        _clienti.Add(cliente);
                        new Thread(() => Servi(cliente)) { IsBackground = true }.Start();
                    }
                }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException) { }
            }) { IsBackground = true }.Start();
        }

        public string Porta => ((IPEndPoint)_ascolto.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        public ConcurrentDictionary<string, byte[]> File { get; } = new();

        /// <summary>Dove smette di rispondere: «chiavi», «ingresso», «guarda», «apri», «scrivi» (non risponde più) o «legge» (non legge nemmeno più).</summary>
        public string MutoA { get; set; } = string.Empty;

        /// <summary>Si è ammutolito.</summary>
        public ManualResetEventSlim Muto { get; } = new();

        public void Dispose()
        {
            _fine.Set();
            _ascolto.Stop();
            foreach (var cliente in _clienti) cliente.Dispose();
        }

        private void Taci(string dove)
        {
            if (MutoA != dove) return;
            Muto.Set();
            _fine.Wait();
        }

        private void Servi(TcpClient cliente)
        {
            try { new Sessione(this, cliente.GetStream()).Servi(); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or CryptographicException) { }
            finally { cliente.Dispose(); }
        }

        private sealed class Sessione(ServerSftpDiProva server, NetworkStream flusso)
        {
            private readonly Dictionary<string, MemoryStream> _aperti = [];
            private Aes? _aes;
            private byte[] _chiaveIn = [], _chiaveOut = [], _macIn = [], _macOut = [];
            private BigInteger _contatoreIn, _contatoreOut;
            private uint _numeroIn, _numeroOut, _canale;
            private int _ricevuti;

            public void Servi()
            {
                flusso.Write("SSH-2.0-prova\r\n"u8);
                string versione = string.Empty;
                for (int b; (b = flusso.ReadByte()) != '\n';) versione += b < 0 ? throw new EndOfStreamException() : (char)b;
                Chiavi(versione.TrimEnd('\r'));
                var dati = new MemoryStream();
                while (true)
                {
                    var m = new Lettore(Ricevi());
                    switch (m.Byte())
                    {
                        case 5: Invia(new Scrittore(6).Testo(m.Stringa())); break; // servizio
                        case 50: // utente
                            server.Taci("ingresso");
                            (_, _, byte[] modo) = (m.Stringa(), m.Stringa(), m.Stringa());
                            bool giusta = modo.AsSpan().SequenceEqual("password"u8) && m.Byte() == 0 && m.Stringa().AsSpan().SequenceEqual("giusta"u8);
                            Invia(giusta ? new Scrittore(52) : new Scrittore(51).Testo("password").Byte(0));
                            break;
                        case 90: // canale
                            m.Stringa();
                            _canale = m.Numero();
                            Invia(new Scrittore(91).Numero(_canale).Numero(0).Numero(Finestra).Numero(32768));
                            break;
                        case 98: Invia(new Scrittore(99).Numero(_canale)); break; // sottosistema sftp
                        case 94:
                            m.Numero();
                            byte[] pezzo = m.Stringa();
                            long dove = dati.Position;
                            dati.Seek(0, SeekOrigin.End);
                            dati.Write(pezzo);
                            dati.Position = dove;
                            while (dati.Length - dati.Position >= 4)
                            {
                                var testa = new byte[4];
                                dati.ReadExactly(testa);
                                int lunga = BinaryPrimitives.ReadInt32BigEndian(testa);
                                if (dati.Length - dati.Position < lunga) { dati.Position -= 4; break; }
                                byte[] richiesta = new byte[lunga];
                                dati.ReadExactly(richiesta);
                                Sftp(new Lettore(richiesta));
                            }
                            if (dati.Position == dati.Length) dati.SetLength(0);
                            Invia(new Scrittore(93).Numero(_canale).Numero((uint)pezzo.Length)); // altra finestra
                            break;
                        case 97: Invia(new Scrittore(97).Numero(_canale)); break; // chiudi il canale
                        case 1: return; // saluto
                    }
                }
            }

            private void Sftp(Lettore r)
            {
                byte tipo = r.Byte();
                if (tipo == 1) { Rispondi(new Scrittore(2).Numero(3)); return; }
                uint id = r.Numero();
                string nome = Encoding.UTF8.GetString(r.Stringa());
                Scrittore Stato(uint codice) => new Scrittore(101).Numero(id).Numero(codice).Testo("").Testo("");
                switch (tipo)
                {
                    case 16: // percorso intero
                        Rispondi(new Scrittore(104).Numero(id).Numero(1).Testo(nome == "." ? "/arrivo" : nome).Testo("").Numero(0));
                        break;
                    case 7 or 17: // attributi
                        server.Taci("guarda");
                        Rispondi(server.File.TryGetValue(Path.GetFileName(nome), out var file) ? new Scrittore(105).Numero(id).Numero(1).Numero(0).Numero((uint)file.Length) : Stato(2));
                        break;
                    case 3: // apri
                        server.Taci("apri");
                        nome = Path.GetFileName(nome);
                        if (!server.File.TryAdd(nome, [])) { Rispondi(Stato(4)); break; }
                        _aperti[nome] = new MemoryStream();
                        Rispondi(new Scrittore(102).Numero(id).Testo(nome));
                        break;
                    case 6: // scrivi
                        r.Numero();
                        _aperti[nome].Position = r.Numero();
                        byte[] blocco = r.Stringa();
                        _aperti[nome].Write(blocco);
                        if (server.MutoA is "scrivi" or "legge" && (_ricevuti += blocco.Length) > 500_000)
                        {
                            server.File[nome] = _aperti[nome].ToArray();
                            server.Taci("legge");
                            server.Muto.Set();
                            break; // riceve ancora ma non conferma più
                        }
                        Rispondi(Stato(0));
                        break;
                    case 4: // chiudi
                        if (_aperti.Remove(nome, out var scritto)) server.File[nome] = scritto.ToArray();
                        Rispondi(Stato(0));
                        break;
                    default: Rispondi(Stato(8)); break;
                }
            }

            private void Rispondi(Scrittore risposta) => Invia(new Scrittore(94).Numero(_canale).Testo(new Scrittore().Testo(risposta.Fine()).Fine()));

            // -------------------------------------------------------------- SSH

            private void Chiavi(string versione)
            {
                byte[] nostre = new Scrittore(20).Grezzo(RandomNumberGenerator.GetBytes(16)).Testo("ecdh-sha2-nistp256").Testo("ecdsa-sha2-nistp256").Testo("aes256-ctr").Testo("aes256-ctr")
                    .Testo("hmac-sha2-256").Testo("hmac-sha2-256").Testo("none").Testo("none").Testo("").Testo("").Byte(0).Numero(0).Fine();
                Invia(new Scrittore().Grezzo(nostre));
                byte[] loro = Ricevi();
                server.Taci("chiavi");
                var m = new Lettore(Ricevi());
                m.Byte();
                byte[] suo = m.Stringa();

                static byte[] Punto(ECParameters p) => [4, .. p.Q.X!, .. p.Q.Y!];
                using var scambio = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
                using var cliente = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = suo[1..33], Y = suo[33..65] } });
                using var identita = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                byte[] segreto = new Scrittore().Intero(scambio.DeriveRawSecretAgreement(cliente.PublicKey)).Fine();
                byte[] mio = Punto(scambio.ExportParameters(false));
                byte[] chiave = new Scrittore().Testo("ecdsa-sha2-nistp256").Testo("nistp256").Testo(Punto(identita.ExportParameters(false))).Fine();
                byte[] impronta = SHA256.HashData(new Scrittore().Testo(versione).Testo("SSH-2.0-prova").Testo(loro).Testo(nostre).Testo(chiave).Testo(suo).Testo(mio).Grezzo(segreto).Fine());
                byte[] firma = identita.SignData(impronta, HashAlgorithmName.SHA256);
                Invia(new Scrittore(31).Testo(chiave).Testo(mio).Testo(new Scrittore().Testo("ecdsa-sha2-nistp256").Testo(new Scrittore().Intero(firma[..32]).Intero(firma[32..]).Fine()).Fine()));
                Invia(new Scrittore(21));
                Ricevi(); // da qui è tutto cifrato

                byte[] Deriva(char lettera) => SHA256.HashData([.. segreto, .. impronta, (byte)lettera, .. impronta]);
                (_contatoreIn, _contatoreOut) = (new BigInteger(Deriva('A').AsSpan(0, 16), isUnsigned: true, isBigEndian: true), new BigInteger(Deriva('B').AsSpan(0, 16), isUnsigned: true, isBigEndian: true));
                (_chiaveIn, _chiaveOut, _macIn, _macOut) = (Deriva('C'), Deriva('D'), Deriva('E'), Deriva('F'));
                _aes = Aes.Create();
            }

            /// <summary>AES in modo contatore, che .NET non ha.</summary>
            private byte[] Cifra(byte[] testo, byte[] chiave, ref BigInteger contatore)
            {
                byte[] flussoChiave = new byte[testo.Length];
                for (int i = 0; i < testo.Length; i += 16)
                {
                    byte[] numero = contatore.ToByteArray(isUnsigned: true, isBigEndian: true);
                    numero.CopyTo(flussoChiave, i + 16 - numero.Length);
                    contatore = (contatore + 1) % (BigInteger.One << 128);
                }
                _aes!.Key = chiave;
                flussoChiave = _aes.EncryptEcb(flussoChiave, PaddingMode.None);
                for (int i = 0; i < testo.Length; i++) flussoChiave[i] ^= testo[i];
                return flussoChiave;
            }

            private static byte[] Mac(byte[] chiave, uint numero, byte[] pacchetto) => HMACSHA256.HashData(chiave, new Scrittore().Numero(numero).Grezzo(pacchetto).Fine());

            private void Invia(Scrittore messaggio)
            {
                byte[] corpo = messaggio.Fine();
                int riempitivo = 16 - ((corpo.Length + 5) % 16);
                if (riempitivo < 4) riempitivo += 16;
                byte[] pacchetto = new Scrittore().Numero((uint)(corpo.Length + riempitivo + 1)).Byte((byte)riempitivo).Grezzo(corpo).Grezzo(new byte[riempitivo]).Fine();
                flusso.Write(_aes is null ? pacchetto : [.. Cifra(pacchetto, _chiaveOut, ref _contatoreOut), .. Mac(_macOut, _numeroOut, pacchetto)]);
                _numeroOut++;
            }

            private byte[] Ricevi()
            {
                byte[] testa = new byte[16];
                flusso.ReadExactly(testa);
                if (_aes is not null) testa = Cifra(testa, _chiaveIn, ref _contatoreIn);
                int lunghezza = BinaryPrimitives.ReadInt32BigEndian(testa);
                byte[] resto = new byte[lunghezza + 4 - 16];
                flusso.ReadExactly(resto);
                if (_aes is not null)
                {
                    resto = Cifra(resto, _chiaveIn, ref _contatoreIn);
                    byte[] mac = new byte[32];
                    flusso.ReadExactly(mac);
                    if (!mac.AsSpan().SequenceEqual(Mac(_macIn, _numeroIn, [.. testa, .. resto]))) throw new CryptographicException("mac");
                }
                _numeroIn++;
                byte[] pacchetto = [.. testa, .. resto];
                return pacchetto[5..(pacchetto.Length - pacchetto[4])];
            }
        }

        private sealed class Lettore(byte[] dati)
        {
            private int _dove;
            public byte Byte() => dati[_dove++];
            public uint Numero() => BinaryPrimitives.ReadUInt32BigEndian(dati.AsSpan((_dove += 4) - 4));
            public byte[] Stringa()
            {
                int lunga = (int)Numero();
                return dati[_dove..(_dove += lunga)];
            }
        }

        private sealed class Scrittore
        {
            private readonly MemoryStream _dati = new();
            public Scrittore(params byte[] inizio) => _dati.Write(inizio);
            public Scrittore Byte(byte valore) => Grezzo([valore]);
            public Scrittore Grezzo(byte[] valore) { _dati.Write(valore); return this; }
            public Scrittore Testo(byte[] valore) => Numero((uint)valore.Length).Grezzo(valore);
            public Scrittore Testo(string valore) => Testo(Encoding.UTF8.GetBytes(valore));
            public Scrittore Numero(uint valore)
            {
                byte[] b = new byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(b, valore);
                return Grezzo(b);
            }

            /// <summary>Un intero positivo come lo vuole SSH: senza zeri davanti, tranne quello che lo tiene positivo.</summary>
            public Scrittore Intero(byte[] valore)
            {
                byte[] senza = [.. valore.SkipWhile(b => b == 0)];
                return Testo(senza.Length > 0 && senza[0] >= 0x80 ? [0, .. senza] : senza);
            }
            public byte[] Fine() => _dati.ToArray();
        }
    }
}
