#region Using declarations
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using NinjaTrader.Cbi;
using NinjaTrader.Code;
using NinjaTrader.NinjaScript;
#endregion

// =========================================================================================================
// MÓDULO COMPARTIDO: Tick610_JournalExporter
// Puente de solo lectura entre estrategias NinjaTrader 8 (Tick610_*) y TradingJournalWeb (Opción B + C).
//
// PRINCIPIOS DE DISEÑO:
//   1. CERO BLOQUEO EN TICK / BARRA: Toda operación HTTP o escritura a disco corre en Task.Run con un JSON
//      inmutable pre-serializado en memoria (nunca toca objetos de NinjaTrader desde hilos secundarios).
//   2. CERO DEPENDENCIAS EXTERNAS: Serializador JSON propio con CultureInfo.InvariantCulture para garantizar
//      puntos decimales y fechas ISO "yyyy-MM-ddTHH:mm:ss" sin librerías adicionales.
//   3. CANDADO POR RUNID Y SELLADO:
//      - LIVE / SIM: Persiste un único RunId por día mientras no llegue el cierre de las 16:00 RTH.
//      - PLAYBACK: Genera un RunId nuevo por cada corrida; si la Web responde HTTP 409 (día ya cargado),
//        no duplica a inbox/ porque la Web ya registró el rechazo en ingestLogs.
//   4. FALLBACK OFFLINE: Si el servidor HTTP no responde o da error 5xx, guarda el JSON en data/inbox/ con
//      transportNote explicando el motivo. Si falla disco, registra en log local de emergencia.
// =========================================================================================================

namespace NinjaTrader.NinjaScript.Strategies
{
    /// <summary>
    /// Representa una pata individual cerrada (contrato/orden) tal como la reporta SystemPerformance.AllTrades.
    /// </summary>
    public sealed class JournalLegRecord
    {
        public string EntryName { get; set; }
        public string ExitName { get; set; }
        public int Qty { get; set; }
        public double EntryPrice { get; set; }
        public double ExitPrice { get; set; }
        public DateTime EntryTime { get; set; }
        public DateTime ExitTime { get; set; }
        public double NetPnl { get; set; }
        public double Commission { get; set; }
        public int Bars { get; set; }
        public double Mae { get; set; }
        public double Mfe { get; set; }
    }

    /// <summary>
    /// Paquete consolidado de una campaña completa (1 o más patas entre Flat -> Posición -> Flat).
    /// </summary>
    public sealed class JournalCampaignData
    {
        public string SetupName { get; set; }
        public string Direction { get; set; } // "LONG" o "SHORT"
        public List<JournalLegRecord> Legs { get; set; }
        public Dictionary<string, object> Telemetry { get; set; }
        public string RawLog { get; set; }
        public List<string> Tags { get; set; }
        public string TraderNotes { get; set; }
    }

    /// <summary>
    /// Exportador reutilizable para enviar telemetría, logs, auto-tags y cierres de sesión a TradingJournalWeb.
    /// </summary>
    public sealed class Tick610_JournalExporter
    {
        // Límites protectores para mantener mínimo uso de RAM en gráficas de 610 ticks
        private const int MaxPreEntryLines = 15;
        private const int MaxCampaignLogChars = 48000;
        private const int HttpTimeoutMs = 3000;

        // Estado de configuración e identidad de la estrategia propietaria
        private readonly object syncLock = new object();
        private readonly Queue<string> preEntryRingBuffer = new Queue<string>(MaxPreEntryLines + 2);
        private readonly StringBuilder activeCampaignLog = new StringBuilder(2048);
        private readonly Dictionary<string, string> runIdsByDate = new Dictionary<string, string>();
        private readonly HashSet<string> sealedDates = new HashSet<string>();
        private readonly Dictionary<string, int> exportedCountByDate = new Dictionary<string, int>();

        private bool isInCampaign = false;
        private bool hasObservedRthToday = false;
        private string currentActiveDate = string.Empty;
        private bool isCurrentPlaybackRunBlocked = false;

        public bool Enabled { get; private set; }
        public string EndpointUrl { get; private set; }
        public string InboxDirectory { get; private set; }
        public string AccountName { get; private set; }
        public string AccountType { get; private set; }
        public string EnvironmentName { get; private set; }
        public string StrategyCodeName { get; private set; }
        public string StrategyVersion { get; private set; }
        public string InstrumentName { get; private set; }
        public PrintTo OutputTarget { get; private set; }
        public Dictionary<string, object> SessionParameters { get; private set; }

        /// <summary>
        /// Inicializa el exportador con el contexto de la estrategia en State.DataLoaded.
        /// Nunca habilita envíos en modo Backtest / Strategy Analyzer para evitar contaminar datos reales.
        /// </summary>
        public void Configure(
            bool enabled,
            string endpointUrl,
            string inboxDirectory,
            Account account,
            bool isHeadlessBacktest,
            string strategyCodeName,
            string strategyVersion,
            string instrumentName,
            Dictionary<string, object> sessionParameters,
            PrintTo outputTarget = PrintTo.OutputTab1)
        {
            lock (syncLock)
            {
                EndpointUrl = string.IsNullOrWhiteSpace(endpointUrl)
                    ? "http://localhost:3000/api/ingest"
                    : endpointUrl.Trim();
                InboxDirectory = string.IsNullOrWhiteSpace(inboxDirectory)
                    ? @"C:\Users\carlo\ProyectosCarlos\TradingJournalWeb\data\inbox"
                    : inboxDirectory.Trim();

                StrategyCodeName = string.IsNullOrWhiteSpace(strategyCodeName) ? "UnknownStrategy" : strategyCodeName.Trim();
                StrategyVersion = NormalizeVersionTag(strategyVersion);
                InstrumentName = string.IsNullOrWhiteSpace(instrumentName) ? "MES" : instrumentName.Trim();
                SessionParameters = sessionParameters ?? new Dictionary<string, object>();
                OutputTarget = outputTarget;

                ResolveEnvironment(account, isHeadlessBacktest);

                // Regla estricta de seguridad: en Strategy Analyzer / Backtest histórico siempre se desactiva
                Enabled = enabled && !string.Equals(EnvironmentName, "BACKTEST", StringComparison.OrdinalIgnoreCase);

                preEntryRingBuffer.Clear();
                activeCampaignLog.Clear();
                runIdsByDate.Clear();
                sealedDates.Clear();
                exportedCountByDate.Clear();
                isInCampaign = false;
                hasObservedRthToday = false;
                currentActiveDate = string.Empty;
                isCurrentPlaybackRunBlocked = false;
            }
        }

        /// <summary>
        /// Normaliza la versión para que coincida con el catálogo de la Web (ej. "9.0" -> "v9.0").
        /// </summary>
        private static string NormalizeVersionTag(string rawVersion)
        {
            if (string.IsNullOrWhiteSpace(rawVersion)) return "v1.0";
            string trimmed = rawVersion.Trim();
            return trimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase)
                ? "v" + trimmed.Substring(1)
                : "v" + trimmed;
        }

        /// <summary>
        /// Determina cuenta y entorno real (BACKTEST / PLAYBACK / SIM / LIVE) usando los metadatos de NT8.
        /// </summary>
        private void ResolveEnvironment(Account account, bool isHeadlessBacktest)
        {
            AccountName = (account != null && !string.IsNullOrWhiteSpace(account.Name))
                ? account.Name.Trim()
                : (isHeadlessBacktest ? "Backtest101" : "Sim101");

            if (isHeadlessBacktest)
            {
                EnvironmentName = "BACKTEST";
                AccountType = "SIM";
                return;
            }

            bool isPlaybackConn = (Connection.PlaybackConnection != null &&
                                   account != null &&
                                   account.Connection == Connection.PlaybackConnection);

            if (isPlaybackConn || AccountName.IndexOf("Playback", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                EnvironmentName = "PLAYBACK";
                AccountType = "PLAYBACK";
                return;
            }

            bool isDemoConn = (account != null && account.Connection != null &&
                               account.Connection.Options != null && account.Connection.Options.IsDemo);

            if (isDemoConn || AccountName.StartsWith("Sim", StringComparison.OrdinalIgnoreCase))
            {
                EnvironmentName = "SIM";
                AccountType = "SIM";
                return;
            }

            EnvironmentName = "LIVE";
            AccountType = "LIVE";
        }

        /// <summary>
        /// Marca el inicio de una barra SOLO en tiempo real/Playback (ignora State.Historical de precarga)
        /// para detectar cambio de fecha (feriados/cierres tempranos) y sellar días $0.00 pendientes.
        /// </summary>
        public void NotifyBarTime(DateTime barTime, int startTimeHhmmss, int forceCloseHhmmss, bool isRealtime)
        {
            if (!Enabled || !isRealtime) return;

            string barDateStr = barTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            int hhmmss = (barTime.Hour * 10000) + (barTime.Minute * 100) + barTime.Second;

            string dateToFinalize = null;
            bool dateToFinalizeWasZero = false;

            lock (syncLock)
            {
                if (string.IsNullOrEmpty(currentActiveDate))
                {
                    currentActiveDate = barDateStr;
                }
                else if (!string.Equals(currentActiveDate, barDateStr, StringComparison.Ordinal))
                {
                    // Cambió la fecha de la gráfica: si la fecha anterior vio horario RTH y aún no se selló, cerrarla ahora
                    if (hasObservedRthToday && !sealedDates.Contains(currentActiveDate))
                    {
                        dateToFinalize = currentActiveDate;
                        int countPrev = exportedCountByDate.ContainsKey(currentActiveDate) ? exportedCountByDate[currentActiveDate] : 0;
                        dateToFinalizeWasZero = (countPrev == 0);
                        sealedDates.Add(currentActiveDate);
                    }

                    currentActiveDate = barDateStr;
                    hasObservedRthToday = false;
                    isCurrentPlaybackRunBlocked = false;
                }

                if (hhmmss >= startTimeHhmmss && hhmmss < forceCloseHhmmss)
                {
                    hasObservedRthToday = true;
                }
            }

            if (!string.IsNullOrEmpty(dateToFinalize))
            {
                DispatchSessionSeal(dateToFinalize, dateToFinalizeWasZero);
            }
        }

        /// <summary>
        /// Cierra y sella explícitamente la sesión del día actual al llegar a ForceCloseTime (16:00 EST).
        /// Si no hubo operaciones ejecutadas, reporta automáticamente el día como $0.00 (isZeroTradeDay = true).
        /// </summary>
        public void NotifyForceCloseReached(DateTime barTime, bool isRealtime)
        {
            if (!Enabled || !isRealtime) return;

            string dateStr = barTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            bool isZeroTradeDay = false;
            bool shouldDispatch = false;

            lock (syncLock)
            {
                if (!hasObservedRthToday || sealedDates.Contains(dateStr))
                    return;

                sealedDates.Add(dateStr);
                int count = exportedCountByDate.ContainsKey(dateStr) ? exportedCountByDate[dateStr] : 0;
                isZeroTradeDay = (count == 0);
                shouldDispatch = true;
            }

            if (shouldDispatch)
            {
                DispatchSessionSeal(dateStr, isZeroTradeDay);
            }
        }

        /// <summary>
        /// Al detenerse o finalizar un Playback antes de las 16:00, registra el día $0.00 si la sesión ya arrancó RTH y no tuvo trades.
        /// En LIVE/SIM NO sella al cerrar NT8 para permitir pausar a mediodía (11:00 AM) y retomar en la tarde (2:00 PM) con el mismo RunId.
        /// </summary>
        public void NotifyTerminated()
        {
            if (!Enabled) return;

            string dateToFinalize = null;
            lock (syncLock)
            {
                if (!string.Equals(EnvironmentName, "PLAYBACK", StringComparison.Ordinal))
                    return;

                if (!string.IsNullOrEmpty(currentActiveDate) &&
                    hasObservedRthToday &&
                    !sealedDates.Contains(currentActiveDate))
                {
                    int count = exportedCountByDate.ContainsKey(currentActiveDate) ? exportedCountByDate[currentActiveDate] : 0;
                    if (count == 0)
                    {
                        sealedDates.Add(currentActiveDate);
                        dateToFinalize = currentActiveDate;
                    }
                }
            }

            if (!string.IsNullOrEmpty(dateToFinalize))
            {
                DispatchSessionSeal(dateToFinalize, true);
            }
        }

        /// <summary>
        /// Registra una línea en el buffer circular previo a la entrada o en el buffer de la campaña activa.
        /// </summary>
        public void AppendLogLine(string message)
        {
            if (!Enabled || string.IsNullOrWhiteSpace(message)) return;

            lock (syncLock)
            {
                if (isInCampaign)
                {
                    if (activeCampaignLog.Length < MaxCampaignLogChars)
                    {
                        if (activeCampaignLog.Length > 0) activeCampaignLog.AppendLine();
                        activeCampaignLog.Append(message.TrimEnd());
                    }
                }
                else
                {
                    preEntryRingBuffer.Enqueue(message.TrimEnd());
                    while (preEntryRingBuffer.Count > MaxPreEntryLines)
                        preEntryRingBuffer.Dequeue();
                }
            }
        }

        /// <summary>
        /// Marca el inicio de captura aislada de logs para una nueva campaña que acaba de disparar.
        /// Incluye las últimas líneas diagnósticas previas (ej. bloqueos cercanos o filtros) para dar contexto completo.
        /// </summary>
        public void BeginCampaignCapture()
        {
            if (!Enabled) return;

            lock (syncLock)
            {
                isInCampaign = true;
                activeCampaignLog.Clear();
                while (preEntryRingBuffer.Count > 0)
                {
                    if (activeCampaignLog.Length > 0) activeCampaignLog.AppendLine();
                    activeCampaignLog.Append(preEntryRingBuffer.Dequeue());
                }
            }
        }

        /// <summary>
        /// Extrae el log acumulado de la campaña actual y reinicia el estado de captura en memoria.
        /// Limpia también el buffer pre-entrada para evitar que residuos del cierre se cuelen en la siguiente campaña.
        /// </summary>
        public string ConsumeCampaignLog()
        {
            lock (syncLock)
            {
                string result = activeCampaignLog.ToString();
                activeCampaignLog.Clear();
                preEntryRingBuffer.Clear();
                isInCampaign = false;
                return result;
            }
        }

        /// <summary>
        /// Envía de forma asíncrona una campaña cerrada al Journal Web (HTTP con respaldo automático en data/inbox/).
        /// </summary>
        public void ExportCampaignAsync(JournalCampaignData campaignData, bool isRealtime = true)
        {
            if (!Enabled || !isRealtime || campaignData == null || campaignData.Legs == null || campaignData.Legs.Count == 0)
                return;

            // 1. Consolidar fechas extremas, cantidad total y UID determinístico compatible con nt8-parser.ts
            DateTime minEntry = campaignData.Legs[0].EntryTime;
            DateTime maxExit = campaignData.Legs[0].ExitTime;
            double firstLegEntryPrice = campaignData.Legs[0].EntryPrice;
            int totalQty = 0;
            double totalNet = 0.0;

            for (int i = 0; i < campaignData.Legs.Count; i++)
            {
                JournalLegRecord leg = campaignData.Legs[i];
                if (leg.EntryTime < minEntry)
                {
                    minEntry = leg.EntryTime;
                    firstLegEntryPrice = leg.EntryPrice;
                }
                if (leg.ExitTime > maxExit)
                    maxExit = leg.ExitTime;

                totalQty += Math.Max(1, leg.Qty);
                totalNet += leg.NetPnl;
            }

            string sessionDate = minEntry.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string entryIso = minEntry.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            string exitIso = maxExit.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

            string externalUid = ComputeCampaignExternalUid(
                AccountName,
                StrategyCodeName,
                InstrumentName,
                campaignData.Direction,
                entryIso,
                firstLegEntryPrice,
                totalQty);

            string runId;
            bool runAlreadyBlockedOffline = false;
            lock (syncLock)
            {
                runId = GetOrCreateRunIdLocked(sessionDate, false);
                if (!exportedCountByDate.ContainsKey(sessionDate))
                    exportedCountByDate[sessionDate] = 0;
                exportedCountByDate[sessionDate] = exportedCountByDate[sessionDate] + 1;

                // Si esta corrida Playback ya fue bloqueada y estamos sin conexión, mantenemos trazabilidad
                runAlreadyBlockedOffline = isCurrentPlaybackRunBlocked;
            }

            // 2. Construir objeto raíz bajo contrato schemaVersion 1.0 + extensiones de candado RunId
            Dictionary<string, object> payload = BuildRootPayload(
                sessionDate: sessionDate,
                runId: runId,
                sealSession: false,
                isZeroTradeDay: false,
                sessionNotes: string.Format(CultureInfo.InvariantCulture, "Auto NT8 · Opción C ({0})", AccountName),
                transportNote: runAlreadyBlockedOffline ? "Corrida marcada previamente como bloqueada por el servidor Web." : null);

            List<object> legMaps = new List<object>(campaignData.Legs.Count);
            for (int i = 0; i < campaignData.Legs.Count; i++)
            {
                JournalLegRecord leg = campaignData.Legs[i];
                legMaps.Add(new Dictionary<string, object>
                {
                    { "entryName", leg.EntryName },
                    { "exitName", leg.ExitName },
                    { "qty", Math.Max(1, leg.Qty) },
                    { "entryPrice", Math.Round(leg.EntryPrice, 4) },
                    { "exitPrice", Math.Round(leg.ExitPrice, 4) },
                    { "entryTime", leg.EntryTime.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) },
                    { "exitTime", leg.ExitTime.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) },
                    { "netPnl", Math.Round(leg.NetPnl, 2) },
                    { "commission", Math.Round(leg.Commission, 2) },
                    { "bars", Math.Max(0, leg.Bars) },
                    { "mae", Math.Round(leg.Mae, 2) },
                    { "mfe", Math.Round(leg.Mfe, 2) }
                });
            }

            Dictionary<string, object> campaignMap = new Dictionary<string, object>
            {
                { "externalUid", externalUid },
                { "setupName", string.IsNullOrWhiteSpace(campaignData.SetupName) ? "General" : campaignData.SetupName },
                { "direction", campaignData.Direction },
                { "entryTime", entryIso },
                { "exitTime", exitIso },
                { "telemetry", campaignData.Telemetry },
                { "rawLog", campaignData.RawLog ?? string.Empty },
                { "tags", campaignData.Tags ?? new List<string>() },
                { "traderNotes", campaignData.TraderNotes ?? string.Empty },
                { "legs", legMaps }
            };

            payload["campaign"] = campaignMap;

            // Capturar copia inmutable del destino antes de saltar al hilo en segundo plano
            string endpoint = EndpointUrl;
            string inboxDir = InboxDirectory;
            PrintTo outputTab = OutputTarget;
            string fileHint = string.Format(
                CultureInfo.InvariantCulture,
                "{0}_{1}_{2}_{3}_{4:HHmmss}_{5}",
                sessionDate,
                SanitizeFileSegment(StrategyCodeName),
                SanitizeFileSegment(AccountName),
                campaignData.SetupName,
                minEntry,
                externalUid.Substring(0, 8));
            string summaryLabel = string.Format(
                CultureInfo.InvariantCulture,
                "{0} {1} {2:+$0.00;-$0.00;$0.00}",
                campaignData.SetupName,
                campaignData.Direction,
                totalNet);

            Task.Run(() => DispatchJsonPayload(payload, endpoint, inboxDir, fileHint, summaryLabel, outputTab, isSealHeartbeat: false));
        }

        /// <summary>
        /// Envía el pulso de cierre de sesión (sellado 16:00 RTH y/o día $0.00).
        /// </summary>
        private void DispatchSessionSeal(string sessionDate, bool isZeroTradeDay)
        {
            string runId;
            lock (syncLock)
            {
                runId = GetOrCreateRunIdLocked(sessionDate, markLocalSealed: true);
            }

            string sessionNote = isZeroTradeDay
                ? string.Format(CultureInfo.InvariantCulture, "Auto NT8 · Sesión sin ejecuciones ($0.00) ({0})", AccountName)
                : string.Format(CultureInfo.InvariantCulture, "Auto NT8 · Cierre RTH sellado ({0})", AccountName);

            Dictionary<string, object> payload = BuildRootPayload(
                sessionDate: sessionDate,
                runId: runId,
                sealSession: true,
                isZeroTradeDay: isZeroTradeDay,
                sessionNotes: sessionNote,
                transportNote: null);

            string endpoint = EndpointUrl;
            string inboxDir = InboxDirectory;
            PrintTo outputTab = OutputTarget;
            string fileHint = string.Format(
                CultureInfo.InvariantCulture,
                "{0}_{1}_{2}_{3}",
                sessionDate,
                SanitizeFileSegment(StrategyCodeName),
                SanitizeFileSegment(AccountName),
                isZeroTradeDay ? "ZERO_DAY" : "SEAL_RTH");
            string summaryLabel = isZeroTradeDay ? ("Día $0.00 " + sessionDate) : ("Sellado RTH " + sessionDate);

            Task.Run(() => DispatchJsonPayload(payload, endpoint, inboxDir, fileHint, summaryLabel, outputTab, isSealHeartbeat: true));
        }

        /// <summary>
        /// Construye el diccionario base compartido entre campañas y pulsos de cierre diario.
        /// </summary>
        private Dictionary<string, object> BuildRootPayload(
            string sessionDate,
            string runId,
            bool sealSession,
            bool isZeroTradeDay,
            string sessionNotes,
            string transportNote)
        {
            Dictionary<string, object> sessionMap = new Dictionary<string, object>
            {
                { "date", sessionDate },
                { "instrument", InstrumentName },
                { "environment", EnvironmentName },
                { "parameters", SessionParameters },
                { "isZeroTradeDay", isZeroTradeDay },
                { "notes", sessionNotes },
                { "runId", runId },
                { "sealSession", sealSession }
            };

            if (!string.IsNullOrWhiteSpace(transportNote))
            {
                sessionMap["transportNote"] = transportNote;
            }

            return new Dictionary<string, object>
            {
                { "schemaVersion", "1.0" },
                { "account", new Dictionary<string, object>
                    {
                        { "name", AccountName },
                        { "type", AccountType }
                    }
                },
                { "strategy", new Dictionary<string, object>
                    {
                        { "codeName", StrategyCodeName },
                        { "version", StrategyVersion }
                    }
                },
                { "session", sessionMap }
            };
        }

        /// <summary>
        /// Resuelve el RunId para una fecha de sesión:
        /// - En PLAYBACK: único por corrida en memoria (nunca reutiliza archivos previos).
        /// - En LIVE/SIM: persiste en disco hasta el sellado RTH (16:00) para sobrevivir reinicios intradía.
        /// </summary>
        private string GetOrCreateRunIdLocked(string sessionDate, bool markLocalSealed)
        {
            string runId;
            if (!runIdsByDate.TryGetValue(sessionDate, out runId))
            {
                if (string.Equals(EnvironmentName, "PLAYBACK", StringComparison.Ordinal))
                {
                    runId = string.Format(
                        CultureInfo.InvariantCulture,
                        "PB_{0}_{1}",
                        DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture),
                        Guid.NewGuid().ToString("N").Substring(0, 8));
                }
                else
                {
                    runId = LoadOrCreateLiveSimRunId(sessionDate, markLocalSealed);
                }
                runIdsByDate[sessionDate] = runId;
            }
            else if (markLocalSealed && !string.Equals(EnvironmentName, "PLAYBACK", StringComparison.Ordinal))
            {
                SaveLiveSimRunState(sessionDate, runId, isSealed: true);
            }

            return runId;
        }

        private string GetStateFilePath(string sessionDate)
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string stateDir = Path.Combine(docs, "NinjaTrader 8", "bin", "Custom", "Strategies", "Tick610", ".journal_run_state");
            string fileName = string.Format(
                CultureInfo.InvariantCulture,
                "{0}_{1}_{2}_{3}_{4}.state",
                SanitizeFileSegment(EnvironmentName),
                SanitizeFileSegment(AccountName),
                SanitizeFileSegment(StrategyCodeName),
                SanitizeFileSegment(StrategyVersion),
                sessionDate);
            return Path.Combine(stateDir, fileName);
        }

        private string LoadOrCreateLiveSimRunId(string sessionDate, bool markLocalSealed)
        {
            try
            {
                string path = GetStateFilePath(sessionDate);
                if (File.Exists(path))
                {
                    string[] parts = File.ReadAllText(path, Encoding.UTF8).Trim().Split('|');
                    if (parts.Length >= 2 && !string.IsNullOrWhiteSpace(parts[0]))
                    {
                        bool wasSealed = string.Equals(parts[1], "SEALED", StringComparison.OrdinalIgnoreCase);
                        if (!wasSealed)
                        {
                            if (markLocalSealed)
                                SaveLiveSimRunState(sessionDate, parts[0], true);
                            return parts[0];
                        }
                        // Si ya estaba sellado, igual devolvemos un RunId nuevo para que el candado de la Web lo detecte y registre el rechazo
                    }
                }

                string prefix = string.Equals(EnvironmentName, "LIVE", StringComparison.Ordinal) ? "LIVE" : "SIM";
                string freshRunId = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}_{1}_{2}",
                    prefix,
                    DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture),
                    Guid.NewGuid().ToString("N").Substring(0, 8));

                SaveLiveSimRunState(sessionDate, freshRunId, markLocalSealed);
                return freshRunId;
            }
            catch
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}_{1}_{2}",
                    EnvironmentName,
                    DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture),
                    Guid.NewGuid().ToString("N").Substring(0, 8));
            }
        }

        private void SaveLiveSimRunState(string sessionDate, string runId, bool isSealed)
        {
            try
            {
                string path = GetStateFilePath(sessionDate);
                string dir = Path.GetDirectoryName(path);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, runId + "|" + (isSealed ? "SEALED" : "OPEN"), Encoding.UTF8);
            }
            catch
            {
                // Silencioso para no afectar la operación; la Web mantiene el candado definitivo
            }
        }

        /// <summary>
        /// Ejecuta el envío HTTP POST y, únicamente si hay fallo de red/timeout/5xx, cae a carpeta data/inbox/.
        /// Ante HTTP 409/400 NO escribe en inbox/ porque el servidor Web ya recibió y registró el evento en ingestLogs.
        /// </summary>
        private void DispatchJsonPayload(
            Dictionary<string, object> payload,
            string endpointUrl,
            string inboxDir,
            string fileHint,
            string summaryLabel,
            PrintTo outputTab,
            bool isSealHeartbeat)
        {
            string jsonBody = SerializeJson(payload);

            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(endpointUrl);
                req.Method = "POST";
                req.ContentType = "application/json; charset=utf-8";
                req.Timeout = HttpTimeoutMs;
                req.ReadWriteTimeout = HttpTimeoutMs;

                byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
                req.ContentLength = bytes.Length;

                using (Stream reqStream = req.GetRequestStream())
                {
                    reqStream.Write(bytes, 0, bytes.Length);
                }

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    int code = (int)resp.StatusCode;
                    string respText = ReadResponseText(resp);
                    if (code >= 200 && code < 300)
                    {
                        SafeOutputPrint(
                            string.Format(CultureInfo.InvariantCulture,
                                "{0:HH:mm:ss} - [JOURNAL WEB | HTTP {1}] {2} ({3}) enviado correctamente.",
                                DateTime.Now, code, StrategyCodeName, summaryLabel),
                            outputTab);
                        return;
                    }

                    // Cualquier otro código inesperado se trata abajo
                    FallbackToInbox(payload, inboxDir, fileHint, summaryLabel, string.Format(CultureInfo.InvariantCulture, "HTTP {0}: {1}", code, respText), outputTab);
                }
            }
            catch (WebException wex)
            {
                HttpWebResponse errorResp = wex.Response as HttpWebResponse;
                if (errorResp != null)
                {
                    int statusCode = (int)errorResp.StatusCode;
                    string bodyText = ReadResponseText(errorResp);
                    errorResp.Close();

                    // HTTP 4xx (ej. 409 Conflict por sesión/RunId bloqueado o 400 Bad Request):
                    // El servidor YA procesó y guardó el FAIL en ingestLogs -> NO duplicar en inbox/
                    if (statusCode >= 400 && statusCode < 500)
                    {
                        if (statusCode == 409 && !isSealHeartbeat)
                        {
                            lock (syncLock) { isCurrentPlaybackRunBlocked = true; }
                        }

                        SafeOutputPrint(
                            string.Format(CultureInfo.InvariantCulture,
                                "{0:HH:mm:ss} - [JOURNAL WEB | RECHAZADO HTTP {1}] {2} ({3}). Motivo Web: {4}",
                                DateTime.Now, statusCode, StrategyCodeName, summaryLabel, Truncate(bodyText, 220)),
                            outputTab);
                        return;
                    }

                    // Error 5xx del servidor -> sí respaldamos en inbox/ para reintentar
                    FallbackToInbox(payload, inboxDir, fileHint, summaryLabel, string.Format(CultureInfo.InvariantCulture, "HTTP {0}: {1}", statusCode, Truncate(bodyText, 120)), outputTab);
                    return;
                }

                // Error de transporte (servidor apagado, connection refused, timeout, DNS) -> respaldo automático a inbox/
                FallbackToInbox(payload, inboxDir, fileHint, summaryLabel, wex.Message, outputTab);
            }
            catch (Exception ex)
            {
                FallbackToInbox(payload, inboxDir, fileHint, summaryLabel, ex.Message, outputTab);
            }
        }

        private void FallbackToInbox(
            Dictionary<string, object> payload,
            string inboxDir,
            string fileHint,
            string summaryLabel,
            string httpErrorReason,
            PrintTo outputTab)
        {
            try
            {
                Dictionary<string, object> sessionMap = payload["session"] as Dictionary<string, object>;
                if (sessionMap != null)
                {
                    sessionMap["transportNote"] = "Fallback automático a inbox/ tras fallo HTTP: " + Truncate(httpErrorReason, 200);
                }

                if (!Directory.Exists(inboxDir))
                    Directory.CreateDirectory(inboxDir);

                string uniqueSuffix = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
                string fileName = string.Format(CultureInfo.InvariantCulture, "{0}_{1}.json", fileHint, uniqueSuffix);
                string finalPath = Path.Combine(inboxDir, fileName);
                string tempPath = finalPath + ".tmp";

                string updatedJson = SerializeJson(payload);
                File.WriteAllText(tempPath, updatedJson, new UTF8Encoding(false));
                File.Move(tempPath, finalPath);

                SafeOutputPrint(
                    string.Format(CultureInfo.InvariantCulture,
                        "{0:HH:mm:ss} - [JOURNAL WEB | RESGUARDO INBOX] {1} ({2}) guardado en inbox/ (HTTP no disponible: {3}).",
                        DateTime.Now, StrategyCodeName, summaryLabel, Truncate(httpErrorReason, 100)),
                    outputTab);
            }
            catch (Exception diskEx)
            {
                LogEmergencyTransportFailure(StrategyCodeName, summaryLabel, httpErrorReason, diskEx.Message, outputTab);
            }
        }

        private static void LogEmergencyTransportFailure(
            string strategyName,
            string summaryLabel,
            string httpReason,
            string diskReason,
            PrintTo outputTab)
        {
            string alert = string.Format(
                CultureInfo.InvariantCulture,
                "{0:yyyy-MM-dd HH:mm:ss} - [JOURNAL WEB | ERROR CRÍTICO TRANSPORTE] {1} ({2}) | HTTP: {3} | Disco: {4}",
                DateTime.Now, strategyName, summaryLabel, httpReason, diskReason);

            SafeOutputPrint(alert, outputTab);

            try
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                string fallbackLogPath = Path.Combine(docs, "NinjaTrader 8", "bin", "Custom", "Strategies", "Tick610", "journal_transport_errors.log");
                File.AppendAllText(fallbackLogPath, alert + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Último recurso silencioso si hasta MyDocuments es de solo lectura
            }
        }

        private static void SafeOutputPrint(string message, PrintTo outputTab)
        {
            try
            {
                Output.Process(message, outputTab);
            }
            catch
            {
                // Silencioso en caso de cierre simultáneo de NinjaTrader
            }
        }

        private static string ReadResponseText(HttpWebResponse response)
        {
            if (response == null) return string.Empty;
            try
            {
                using (Stream s = response.GetResponseStream())
                {
                    if (s == null) return string.Empty;
                    using (StreamReader reader = new StreamReader(s, Encoding.UTF8))
                    {
                        return reader.ReadToEnd();
                    }
                }
            }
            catch
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// Calcula exactamente el mismo SHA-256 usado por nt8-parser.ts en TradingJournalWeb para idempotencia total.
        /// </summary>
        public static string ComputeCampaignExternalUid(
            string accountName,
            string strategyCode,
            string instrument,
            string direction,
            string entryTimeIso,
            double entryPrice,
            int totalQty)
        {
            string raw = string.Format(
                CultureInfo.InvariantCulture,
                "{0}|{1}|{2}|{3}|{4}|{5:F4}|{6}",
                accountName,
                strategyCode,
                instrument,
                direction,
                entryTimeIso,
                entryPrice,
                totalQty);

            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
                StringBuilder hex = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    hex.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return hex.ToString();
            }
        }

        private static string SanitizeFileSegment(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "NA";
            StringBuilder sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                sb.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_');
            }
            return sb.ToString();
        }

        private static string Truncate(string value, int maxLen)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            string clean = value.Replace("\r", " ").Replace("\n", " ").Trim();
            return clean.Length <= maxLen ? clean : clean.Substring(0, maxLen) + "...";
        }

        #region Serializador JSON Ligero (Sin Dependencias Externas)
        public static string SerializeJson(object value)
        {
            StringBuilder sb = new StringBuilder(512);
            WriteJsonValue(sb, value);
            return sb.ToString();
        }

        private static void WriteJsonValue(StringBuilder sb, object value)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }

            string s = value as string;
            if (s != null)
            {
                WriteJsonString(sb, s);
                return;
            }

            if (value is bool)
            {
                sb.Append(((bool)value) ? "true" : "false");
                return;
            }

            if (value is int || value is long || value is short || value is byte)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }

            if (value is double)
            {
                double d = (double)value;
                sb.Append((double.IsNaN(d) || double.IsInfinity(d)) ? "0" : d.ToString("0.######", CultureInfo.InvariantCulture));
                return;
            }

            if (value is float)
            {
                float f = (float)value;
                sb.Append((float.IsNaN(f) || float.IsInfinity(f)) ? "0" : f.ToString("0.######", CultureInfo.InvariantCulture));
                return;
            }

            if (value is decimal)
            {
                sb.Append(((decimal)value).ToString(CultureInfo.InvariantCulture));
                return;
            }

            if (value is DateTime)
            {
                WriteJsonString(sb, ((DateTime)value).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
                return;
            }

            IDictionary<string, object> dict = value as IDictionary<string, object>;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (KeyValuePair<string, object> kv in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteJsonString(sb, kv.Key ?? string.Empty);
                    sb.Append(':');
                    WriteJsonValue(sb, kv.Value);
                }
                sb.Append('}');
                return;
            }

            System.Collections.IEnumerable list = value as System.Collections.IEnumerable;
            if (list != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in list)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteJsonValue(sb, item);
                }
                sb.Append(']');
                return;
            }

            WriteJsonString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        private static void WriteJsonString(StringBuilder sb, string text)
        {
            sb.Append('"');
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c);
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
        #endregion
    }
}
