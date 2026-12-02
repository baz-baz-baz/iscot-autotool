using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PersonalAutomationTool.Tests.Modules.Home.Rete
{
    /// <summary>
    /// Server FTP minimo in memoria, solo su loopback, per provare <c>FtpClientCaricamento</c> con
    /// la vera libreria FluentFTP. Registra <b>ogni comando</b> ricevuto: i test verificano così che
    /// il client non invii mai comandi distruttivi o di navigazione (DELE, RNFR, CWD, MKD, ...).
    /// Risponde come un server reale: anche un STOR su un file esistente lo sovrascriverebbe —
    /// è il client che non deve mai chiederlo.
    /// </summary>
    internal sealed class ServerFtpFinto : IDisposable
    {
        public const string DirectoryIniziale = "/scarichi";

        private readonly TcpListener _ascolto;
        private readonly CancellationTokenSource _cts = new();
        private readonly string _utente;
        private readonly string _password;

        public ServerFtpFinto(string utente, string password)
        {
            _utente = utente;
            _password = password;
            _ascolto = new TcpListener(IPAddress.Loopback, 0);
            _ascolto.Start();
            Porta = ((IPEndPoint)_ascolto.LocalEndpoint).Port;
            _ = Task.Run(AccettaAsync);
        }

        public int Porta { get; }

        /// <summary>File presenti sul server, per percorso assoluto (es. "/scarichi/a.zip").</summary>
        public ConcurrentDictionary<string, byte[]> File { get; } = new(StringComparer.Ordinal);

        /// <summary>Comandi ricevuti, nell'ordine (la password non viene registrata).</summary>
        public ConcurrentQueue<string> Comandi { get; } = new();

        public string[] Verbi => Comandi.Select(c => c.Split(' ')[0].ToUpperInvariant()).ToArray();

        private async Task AccettaAsync()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    var client = await _ascolto.AcceptTcpClientAsync(_cts.Token);
                    _ = Task.Run(() => GestisciAsync(client));
                }
            }
            catch (Exception) when (_cts.IsCancellationRequested)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private string Risolvi(string argomento) =>
            argomento.StartsWith('/') ? argomento : $"{DirectoryIniziale}/{argomento}";

        private static TcpListener NuovoAscoltoDati()
        {
            var ascolto = new TcpListener(IPAddress.Loopback, 0);
            ascolto.Start();
            return ascolto;
        }

        private async Task GestisciAsync(TcpClient client)
        {
            using var _ = client;
            var flusso = client.GetStream();
            var lettore = new StreamReader(flusso, new UTF8Encoding(false));
            var scrittore = new StreamWriter(flusso, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
            TcpListener? dati = null;
            string? utente = null;

            try
            {
                await scrittore.WriteLineAsync("220 Server FTP di prova");

                string? riga;
                while ((riga = await lettore.ReadLineAsync(_cts.Token)) is not null)
                {
                    int spazio = riga.IndexOf(' ');
                    string verbo = (spazio < 0 ? riga : riga[..spazio]).ToUpperInvariant();
                    string argomento = spazio < 0 ? string.Empty : riga[(spazio + 1)..];
                    Comandi.Enqueue(verbo == "PASS" ? "PASS" : riga);

                    switch (verbo)
                    {
                        case "USER":
                            utente = argomento;
                            await scrittore.WriteLineAsync("331 Password required");
                            break;
                        case "PASS":
                            await scrittore.WriteLineAsync(utente == _utente && argomento == _password ? "230 Logged in" : "530 Login incorrect");
                            break;
                        case "FEAT":
                            await scrittore.WriteAsync("211-Features:\r\n SIZE\r\n MDTM\r\n EPSV\r\n PASV\r\n UTF8\r\n211 End\r\n");
                            break;
                        case "OPTS":
                        case "TYPE":
                        case "NOOP":
                        case "MODE":
                        case "STRU":
                            await scrittore.WriteLineAsync("200 OK");
                            break;
                        case "SYST":
                            await scrittore.WriteLineAsync("215 UNIX Type: L8");
                            break;
                        case "PWD":
                        case "XPWD":
                            await scrittore.WriteLineAsync($"257 \"{DirectoryIniziale}\" is the current directory");
                            break;
                        case "SIZE":
                            await scrittore.WriteLineAsync(File.TryGetValue(Risolvi(argomento), out var contenuto)
                                ? $"213 {contenuto.Length}"
                                : "550 File not found");
                            break;
                        case "MDTM":
                            await scrittore.WriteLineAsync(File.ContainsKey(Risolvi(argomento)) ? "213 20260101120000" : "550 File not found");
                            break;
                        case "EPSV":
                            dati?.Stop();
                            dati = NuovoAscoltoDati();
                            await scrittore.WriteLineAsync($"229 Entering Extended Passive Mode (|||{((IPEndPoint)dati.LocalEndpoint).Port}|)");
                            break;
                        case "PASV":
                        {
                            dati?.Stop();
                            dati = NuovoAscoltoDati();
                            int porta = ((IPEndPoint)dati.LocalEndpoint).Port;
                            string indirizzo = string.Join(',', IPAddress.Loopback.GetAddressBytes());
                            await scrittore.WriteLineAsync($"227 Entering Passive Mode ({indirizzo},{porta >> 8},{porta & 255})");
                            break;
                        }
                        case "NLST":
                        case "LIST":
                            if (dati is null) { await scrittore.WriteLineAsync("425 Use PASV first"); break; }
                            await scrittore.WriteLineAsync("150 Opening data connection");
                            using (var connessione = await dati.AcceptTcpClientAsync(_cts.Token))
                            using (var flussoDati = connessione.GetStream())
                            {
                                var nomi = File.Keys
                                    .Where(k => k.StartsWith(DirectoryIniziale + "/", StringComparison.Ordinal))
                                    .Select(k => k[(DirectoryIniziale.Length + 1)..])
                                    .ToList();
                                string elenco = string.Concat(nomi.Select(n => n + "\r\n"));
                                await flussoDati.WriteAsync(Encoding.UTF8.GetBytes(elenco), _cts.Token);
                            }
                            dati.Stop();
                            dati = null;
                            await scrittore.WriteLineAsync("226 Transfer complete");
                            break;
                        case "STOR":
                            if (dati is null) { await scrittore.WriteLineAsync("425 Use PASV first"); break; }
                            await scrittore.WriteLineAsync("150 Ok to send data");
                            using (var connessione = await dati.AcceptTcpClientAsync(_cts.Token))
                            using (var flussoDati = connessione.GetStream())
                            using (var ricevuto = new MemoryStream())
                            {
                                await flussoDati.CopyToAsync(ricevuto, _cts.Token);
                                File[Risolvi(argomento)] = ricevuto.ToArray();
                            }
                            dati.Stop();
                            dati = null;
                            await scrittore.WriteLineAsync("226 Transfer complete");
                            break;
                        case "QUIT":
                            await scrittore.WriteLineAsync("221 Goodbye");
                            return;
                        default:
                            await scrittore.WriteLineAsync("502 Command not implemented");
                            break;
                    }
                }
            }
            catch (Exception) when (_cts.IsCancellationRequested)
            {
            }
            catch (IOException)
            {
                // Client disconnesso bruscamente.
            }
            finally
            {
                dati?.Stop();
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _ascolto.Stop();
            _cts.Dispose();
        }
    }
}
