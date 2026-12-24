using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcFiorenza.Rete;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Rete
{
    /// <summary>Un server in memoria dietro <see cref="IClientSoloAggiunta"/>: ricorda ogni cosa che gli si chiede.</summary>
    internal sealed class ServerInMemoria
    {
        public Dictionary<string, string> File { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Richieste { get; } = [];
        public int Aperte { get; private set; }

        /// <summary>L'identità che presenta; null per non chiedere nulla.</summary>
        public string? Impronta { get; set; }
        public Exception? ErroreConnessione { get; set; }

        /// <summary>Prima di ricevere un file: qui un test può far comparire un altro file, o far cadere la connessione.</summary>
        public Action<string>? PrimaDiRicevere { get; set; }
        public Action<string>? DuranteLaRicezione { get; set; }

        /// <summary>Falso per un server che non sa dire quanto è grande un file.</summary>
        public bool DiceLeDimensioni { get; set; } = true;

        public IClientSoloAggiunta Crea(ConfigurazioneRete configurazione, Func<IdentitaServer, bool> approva) => new Client(this, configurazione, approva);

        private sealed class Client(ServerInMemoria server, ConfigurazioneRete configurazione, Func<IdentitaServer, bool> approva) : IClientSoloAggiunta
        {
            private bool _connesso;

            public void Connetti()
            {
                server.Richieste.Add("connetti");
                server.Aperte++;
                _connesso = true;
                if (server.ErroreConnessione is { } errore) throw errore;
                if (server.Impronta is { } impronta && impronta != configurazione.Impronta && !approva(new IdentitaServer("Chiave", impronta, configurazione.Impronta)))
                    throw new IOException("identità del server non approvata");
            }

            public IReadOnlyList<string> Elenca()
            {
                server.Richieste.Add("elenca");
                return [.. server.File.Keys];
            }

            public bool Esiste(string nome)
            {
                server.Richieste.Add($"esiste {nome}");
                return server.File.ContainsKey(nome);
            }

            public long? Dimensione(string nome)
            {
                server.Richieste.Add($"dimensione {nome}");
                return server.DiceLeDimensioni ? server.File[nome].Length : null; // un carattere per byte
            }

            public bool Aggiungi(Stream contenuto, string nome, Action<long> inviati)
            {
                server.Richieste.Add($"aggiungi {nome}");
                server.PrimaDiRicevere?.Invoke(nome);
                if (server.File.ContainsKey(nome)) return false;
                using var lettore = new StreamReader(contenuto, Encoding.Latin1, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                string testo = lettore.ReadToEnd();
                server.DuranteLaRicezione?.Invoke(nome);
                inviati(contenuto.Length);
                server.File[nome] = testo;
                return true;
            }

            public void Dispose()
            {
                server.Richieste.Add("chiudi");
                if (_connesso) server.Aperte--;
            }
        }
    }

    /// <summary>
    /// Un piccolo server FTP vero, solo su questo PC: serve a leggere i comandi che la libreria manda davvero. L'utente entra in una cartella che
    /// non è la radice, e accanto ce n'è un'altra che non lo riguarda.
    /// </summary>
    internal sealed class ServerFtpDiProva : IDisposable
    {
        public const string Arrivo = "/arrivo";
        private readonly TcpListener _ascolto;
        private readonly IPAddress _indirizzo = Dns.GetHostAddresses("localhost")[0];

        public ServerFtpDiProva()
        {
            _ascolto = new TcpListener(_indirizzo, 0);
            _ascolto.Start();
            _ = Task.Run(async () =>
            {
                try { while (true) _ = ServiAsync(await _ascolto.AcceptTcpClientAsync()); }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException) { }
            });
        }

        public string Porta => ((IPEndPoint)_ascolto.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Per percorso intero.</summary>
        public ConcurrentDictionary<string, byte[]> File { get; } = new();
        public ConcurrentQueue<string> Comandi { get; } = new();

        /// <summary>Quante sessioni sono finite con un saluto.</summary>
        public int Salutate;

        private async Task ServiAsync(TcpClient cliente)
        {
            try
            {
                using (cliente)
                {
                    var flusso = cliente.GetStream();
                    using var lettore = new StreamReader(flusso, new UTF8Encoding(false));
                    using var scrittore = new StreamWriter(flusso, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
                    TcpListener? dati = null;
                    await scrittore.WriteLineAsync("220 pronto");
                    while (await lettore.ReadLineAsync() is { } riga)
                    {
                        Comandi.Enqueue(riga);
                        string comando = riga.Split(' ')[0].ToUpperInvariant(), argomento = riga.Length > comando.Length ? riga[(comando.Length + 1)..] : string.Empty;
                        string percorso = argomento.StartsWith('/') ? argomento : $"{Arrivo}/{argomento}";
                        switch (comando)
                        {
                            case "USER": await scrittore.WriteLineAsync("331 password"); break;
                            case "PASS": await scrittore.WriteLineAsync(argomento == "giusta" ? "230 entrato" : "530 Login incorrect"); break;
                            case "FEAT": await scrittore.WriteLineAsync("211-Extensions:\r\n EPSV\r\n SIZE\r\n UTF8\r\n211 End"); break;
                            case "PWD": await scrittore.WriteLineAsync($"257 \"{Arrivo}\" cartella"); break;
                            case "SYST": await scrittore.WriteLineAsync("215 UNIX Type: L8"); break;
                            case "TYPE" or "OPTS" or "NOOP": await scrittore.WriteLineAsync("200 va bene"); break;
                            case "SIZE": await scrittore.WriteLineAsync(File.TryGetValue(percorso, out var file) ? $"213 {file.Length}" : "550 non c'è"); break;
                            case "EPSV":
                                dati?.Stop();
                                dati = new TcpListener(_indirizzo, 0);
                                dati.Start();
                                await scrittore.WriteLineAsync($"229 Entering Extended Passive Mode (|||{((IPEndPoint)dati.LocalEndpoint).Port}|)");
                                break;
                            case "NLST" or "STOR" when dati is not null:
                                await scrittore.WriteLineAsync("150 dati");
                                using (var canale = await dati.AcceptTcpClientAsync())
                                {
                                    if (comando == "STOR")
                                    {
                                        var ricevuto = new MemoryStream();
                                        await canale.GetStream().CopyToAsync(ricevuto);
                                        File[percorso] = ricevuto.ToArray();
                                    }
                                    else await canale.GetStream().WriteAsync(Encoding.UTF8.GetBytes(string.Concat(File.Keys.Where(f => f.StartsWith(Arrivo + "/")).Select(f => f + "\r\n"))));
                                }
                                await scrittore.WriteLineAsync("226 fatto");
                                break;
                            case "QUIT":
                                System.Threading.Interlocked.Increment(ref Salutate);
                                await scrittore.WriteLineAsync("221 ciao");
                                return;
                            default: await scrittore.WriteLineAsync("502 non esiste"); break;
                        }
                    }
                }
            }
            catch (IOException) { }
        }

        public void Dispose() => _ascolto.Stop();
    }
}
