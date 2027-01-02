#region Using declarations
using System;
using System.IO;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Data;
using NinjaTrader.Core.FloatingPoint;
using NinjaTrader.NinjaScript.Indicators;
using NinjaTrader.NinjaScript.DrawingTools;
#endregion

// =========================================================================================================
// ESTRATEGIA: Tick610_DumboES - "Equipo Dumbo: Relevo en Equipo Monocontrato"
// Desarrollada con Pedagogía y Mentoría de Trading para Gráficas de 610 Ticks en Futuros ES / MES.
// VERSIÓN: 7.0 - "Edición Producción RTH" (BUG-D1 Fijo | Límite Óptimo T3 | Panel 00. Laboratorio / Switches A-B)
//
// CONCEPTO (ELI5):
//   Dumbo es el elefante volador. En lugar de exponer un solo contrato a un retroceso salvaje de la tendencia,
//   Dumbo corre una carrera de relevos en equipo:
//   1. TICKET 1 (El Primer Envión): Dispara al despegue con SL dinámico vivo anclado a la Banda Media (Keltner Midline - 2 ticks)
//      que persigue la pendiente del canal con auditoría completa de TEMA 9 en los logs.
//      - PAUSA TÁCTICA DE CONFIRMACIÓN (v3.3): Si el precio ya venía flotando afuera antes de que la EMA 200 cumpliera
//        sus 40 barras en el abismo, NO disparamos a ciegas en esa barra 40. Dejamos que esa barra cierre y evaluamos
//        al cierre de la siguiente barra (41+) para evitar entrar en velas verdes de rebote y trampas de agotamiento.
//        Si la EMA ya venía con > 40 barras y el precio rompe dando sus 3 barras flotando, el disparo es inmediato.
//      - Si falla el primer envión y toca SL: NO entra en cuarentena; sigue acechando mientras EMA200 siga en abismo.
//   2. TICKET 2 y 3 (Relevos Quirúrgicos a $30 USD con Descanso Táctico y Filtro TEMA 9 - v3.4):
//      - Al cobrar TP, el bot da un descanso táctico de 3 barras (configurable en propiedades).
//      - Tras el descanso, exige que el precio siga a >= 30 ticks de la Banda 3.5 Y que la TEMA 9 siga a favor.
//        Si durante el descanso se produjo un rebote en contra (velas verdes en short o rojas en long), TEMA 9 se dobla
//        y el bot RECHAZA tomar la posta, finalizando la campaña y protegiendo el 100% de las ganancias cosechadas.
//      - TP Limit de $30 USD (la mitad de T1) y SL Escalonado (Opción B: a Banda 3.5, +12tk o +20tk).
//   3. TICKET 4+ (El Gotero Blindado con Peaje Caro): Para soltar un 4to trade o más, exige una distancia extrema de >= 35 ticks
//      (el peaje caro). Si califica, busca $20 USD con SL ceñido a +12 ticks por delante de Banda 3.5 para blindar el botín acumulado.
//   4. CUARENTENA DE SACIEDAD (0 min v3.4): Desactivada por defecto (0 min) para no enjaular la operativa en megatendencias,
//      gobernada inteligentemente por las 3 barras de enfriamiento estructurales.
//   5. ALERTA DE FINA COQUETERÍA (v3.3): Al momento exacto en que la EMA 200 alcanza 40 barras continuas en el abismo
//      (independiente de si el precio está dentro o fuera), emite sonido configurable ("Ding.wav"), dibuja flecha
//      en la gráfica y emite reporte destacado en el log.
// =========================================================================================================

namespace NinjaTrader.NinjaScript.Strategies
{
    public class Tick610_DumboES : Strategy
    {
        #region Constantes Centralizadas
        private const string STRATEGY_VERSION = "7.0";
        #endregion

        // Etiqueta limpia en el panel de la gráfica (oculta la fila gigante de parámetros y URLs de NT8)
        public override string DisplayName
        {
            get { return (State == State.SetDefaults || ChartControl == null) ? Name : string.Format("Dumbo v{0}", STRATEGY_VERSION); }
        }

        #region Enumeraciones
        public enum BandaOpuestaEnum
        {
            [Description("Banda Pequeña 1.75 (Azul)")]
            BandaAzul175,

            [Description("Banda Grande 3.5 (Exterior)")]
            BandaGrande35
        }

        public enum BandaGatilloEnum
        {
            [Description("Banda Pequeña 1.75 (Línea Azul - v4.0 Default)")]
            BandaAzul175,

            [Description("Banda Grande 3.5 (Línea Gris - Clásica)")]
            BandaGrande35
        }
        #endregion

        #region Variables e Indicadores
        // Indicadores Técnicos Principales
        private KeltnerChannel keltnerBig;    // Canal Keltner Grande 3.5 ATR (Estratósfera)
        private KeltnerChannel keltnerSmall;  // Canal Keltner Pequeño 1.75 ATR (Banda Azul)
        private EMA            ema200;        // Media Móvil Exponencial de 200 periodos (Gravedad / Suelo Macro)
        private TEMA           tema9;         // Triple Media Móvil Exponencial de 9 periodos (Micro-Tendencia Rápida Cascada)

        // Contadores de Barras Acumuladas en el Abismo (EMA 200)
        private int barsEmaBelowOppositeCount = 0; // Conteo de barras donde EMA 200 está por debajo de la banda opuesta (para Longs)
        private int barsEmaAboveOppositeCount = 0; // Conteo de barras donde EMA 200 está por encima de la banda opuesta (para Shorts)

        // Contadores de Velas Consecutivas Flotando Fuera de Banda Gatillo
        private int floatingBarsLongCount  = 0; // Barras consecutivas flotando fuera de Banda Gatillo
        private int floatingBarsShortCount = 0; // Barras consecutivas flotando fuera de Banda Gatillo

        // Control de Ola y Re-armado T1 (v5.0)
        private bool isWaveActive              = false; // true si T1 cobró TP y la ola está viva esperando relevos
        private bool hasPriceBeenInsideChannel = false; // Exige que el precio haya estado adentro del canal antes de permitir nuevo T1

        // Control de la Campaña de Relevos (Equipo Dumbo v3.0)
        private int            currentTicketNumber      = 0;     // 0 = Esperando T1, 1 = T1 activo, 2 = T2 activo, etc.
        private int            lastCompletedTicket      = 0;     // Último ticket que cobró su TP con éxito
        private bool           waitingForNextRelay      = false; // Bandera: esperando siguiente barra tras TP para pasar testigo
        private int            relayCheckBar            = -1;    // Barra donde se cobró el TP
        private MarketPosition relayDirection           = MarketPosition.Flat; // Dirección de la campaña (Long o Short)
        private int            lastExitBar              = -999;  // Barra de última salida
        private int            lastReportedTradeCount   = 0;     // Para rastreo en SystemPerformance
        private DateTime       dumboQuarantineEndTime   = DateTime.MinValue; // Cuarentena de saciedad (10 min)

        // Niveles de Precio del Trade Activo
        private double entryPriceGlobal         = 0.0;
        private double currentSlPriceGlobal     = 0.0;
        private double currentTpPriceGlobal     = 0.0;
        private double relayHardCapSlGlobal     = 0.0;   // v6.1: Tope StopMarket intrabar para relevos T2/T3
        private int    entryBarGlobal           = -1;
        private double t1MaxFavorableTicks      = 0.0;   // Máximo MFE alcanzado en ticks durante Ticket 1
        private int    t1MfeLockStage           = 0;     // 0 = Libre | 1 = Nivel 1 (+4tk) | 2 = Nivel 2 (+20tk)
        private bool   t1BlueBandTrailActive    = false; // Mejora 1A: true si T1 pasó su SL a Banda Azul 1.75 por MFE
        private bool   relayUseOuterBandSl      = false; // Mejora 1B: true si T2/T3 inició afuera de Banda 3.5 y ancla ahí su SL
        private double relayMaxFavorableTicks   = 0.0;   // Mejora 1B: Máximo MFE alcanzado en ticks durante T2/T3
        private bool   relayMfeFloorActive      = false; // Mejora 1B: true si T2/T3 activó el piso SL tras MFE en $ USD
        private int    t1CountInLongAbyss       = 0;     // Mejora 2: # de T1 alcistas disparados en el envión actual de EMA 200
        private int    t1CountInShortAbyss      = 0;     // Mejora 2: # de T1 bajistas disparados en el envión actual de EMA 200

        // Control de Interfaz WPF (Botón de Pánico)
        private Chart  chartWindow           = null;
        private System.Windows.Controls.Button panicButton = null;
        private bool   isStrategyActive      = false; // Inicia en pausa en tiempo real
        private bool   isSubscribedToKeys    = false; // Bandera de suscripción a eventos de teclado

        // Adaptabilidad Mini ES vs Micro MES
        private bool   isMicroInstrument     = false;

        // Integración Solo Lectura con TradingJournalWeb (Opción B + C)
        private Tick610_JournalExporter    journalExporter              = new Tick610_JournalExporter();
        private int                        lastEma10tkBlockedBar        = -999;
        private double                     lastEma10tkBlockedDist       = 0.0;
        private int                        lastJournalExportedTradeCount = 0;
        private Dictionary<string, object> activeCampaignTelemetry      = null;
        private List<string>               activeCampaignAutoTags       = new List<string>();
        private string                     activeCampaignContextNote    = string.Empty;
        #endregion

        #region Configuración de Estado (OnStateChange)
        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description                                 = "Tick610_DumboES v7.0: Edición Producción RTH - BUG-D1 corregido, límite óptimo de campaña en T3 (MaxRelayTicket=3) y panel de switches A/B.";
                Name                                        = "Tick610_DumboES";
                Calculate                                   = Calculate.OnBarClose; // Ejecución limpia al cierre de barra
                EntriesPerDirection                         = 1;
                EntryHandling                               = EntryHandling.AllEntries;
                IsExitOnSessionCloseStrategy                = true;
                ExitOnSessionCloseSeconds                   = 30;
                IsFillLimitOnTouch                          = false;
                MaximumBarsLookBack                         = MaximumBarsLookBack.TwoHundredFiftySix;
                OrderFillResolution                         = OrderFillResolution.Standard;
                Slippage                                    = 0;
                StartBehavior                               = StartBehavior.WaitUntilFlat;
                TimeInForce                                 = TimeInForce.Gtc;
                TraceOrders                                 = false;
                RealtimeErrorHandling                       = RealtimeErrorHandling.StopCancelClose;
                BarsRequiredToTrade                         = 200;

                // 01. Información de Versión
                Version                                     = string.Format("v{0} (Producción RTH | Tope T3 | BUG-D1 Fijo)", STRATEGY_VERSION);

                // 02. Gestión de Posición
                Contracts                                   = 1;      // Número de contratos a operar (estricto monocontrato)

                // 03. Horario Operativo RTH Estricto
                StartTime                                   = 93500;  // 09:35 AM EST (inicia 5 min tras apertura)
                StopEntriesTime                             = 154500; // 03:45 PM EST (corta nuevas entradas)
                ForceCloseTime                              = 160000; // 04:00 PM EST (cierra todo antes de la campana)
                FreezeCountersOutsideRth                    = false;  // v7.0: false por defecto (mantiene ganadores matutinos RTH)

                // 04. Parámetros del Disparador Dumbo (Ticket 1)
                BandaGatillo                                = BandaGatilloEnum.BandaAzul175; // v4.0: Banda Azul 1.75 por defecto (despegue temprano)
                FloatingBarsRequired                        = 3;      // Mínimo de velas consecutivas despegadas fuera de Banda Gatillo
                StrictFloatingLowHigh                       = true;   // true: Low > UpperGatillo (Long) / High < LowerGatillo (Short). false: Close fuera.
                MinBarPctInsideChannel                      = 50.0;   // v5.2: Exige que al menos el 50% de la barra esté sumergida adentro de la Banda Azul
                MinSeparationFromBand35Ticks                = 12;     // Regla Estructural: Exige estar al menos 12 ticks por fuera de la Banda Gatillo para Ticket 1
                CooldownBarsAfterExit                       = 3;      // Barras de enfriamiento tras salir de un trade
                RequireTemaSlope                            = true;   // true: Exige pendiente estricta de TEMA 9 a favor
                TemaPeriod                                  = 9;      // Periodo de la media rápida TEMA (idéntica a CascadaVega)
                TemaSlopeLookback                           = 2;      // Barras hacia atrás para medir la pendiente de TEMA 9
                T1MaxTemaSlope                              = 0.0;    // v7.0: 0.0 apagado por defecto (filtro opcional de velocidad máxima TEMA 9 en pts/barra)
                RequireT1TriggerCandleColor                 = false;  // v7.0: false por defecto (no retrasa entradas T1)

                // 05. Filtro Macro EMA 200 en el Abismo y Alertas
                MinBarsEmaOpposite                          = 40;     // Mínimo de barras continuas con la EMA 200 fuera del canal opuesto (40 barras v3.0)
                EmaOppositeBandTarget                       = BandaOpuestaEnum.BandaGrande35; // Umbral: fuera del Canal Grande 3.5 opuesto
                EmaSlopeLookback                            = 3;      // Barras para medir la pendiente de la EMA 200
                RequireEmaSlope                             = true;   // Exigir que la pendiente de EMA 200 esté a favor del trade
                MinEmaDistanceFromBigBandTicks              = 10.0;   // v5.31: Separación mínima (>= 10 ticks) entre EMA 200 y banda externa 3.5 al disparar Ticket 1
                SoundAlertEma40                             = "Ding.wav"; // Archivo de sonido para alerta de EMA 40b en sounds/
                EnableEma40Sound                            = true;   // Activar sonido de campanita al tocar 40 barras
                EnableEma40Visual                           = true;   // Activar flecha y texto en gráfica al tocar 40 barras

                // 06. Campaña de Relevos: Metas de Take Profit ($ USD)
                Ticket1TpDollars                            = 60.0;   // TP Limit Ticket 1: $60 MES / $600 ES (48 ticks = 12 pts)
                Ticket23TpDollars                           = 30.0;   // TP Limit Tickets 2 y 3: $30 MES / $300 ES (24 ticks = 6 pts - la mitad de T1)
                Ticket4PlusTpDollars                        = 20.0;   // TP Limit Tickets 4+: $20 MES / $200 ES (16 ticks = 4 pts)

                // 07. Campaña de Relevos: Distancias Mínimas y Relevos
                RelayCooldownBars                           = 3;      // Barras de descanso táctico entre relevos T2 y T3 (3 barras v5.2)
                RelayLateCooldownBars                       = 5;      // Barras de descanso táctico ampliado si se habilitan relevos T4+
                MaxRelayTicket                              = 3;      // v7.0: Límite óptimo probado (cierra campaña tras T3 protegiendo PF y WR)
                RelayMinDistanceTicks                       = 30;     // Ticks mínimos fuera de Banda 3.5 para habilitar Tickets 2 y 3
                RelayLateMinDistanceTicks                   = 35;     // Ticks mínimos fuera de Banda 3.5 para habilitar Tickets 4 en adelante (El Peaje Caro)

                // 08. Opción B: Salto Escalonado de Stop Loss y Candado MFE en T1
                StagedStage1DistanceTicks                   = 35;     // Umbral de distancia para Stage 1 (35 a 39 ticks)
                StagedStage1SlAdvanceTicks                  = 12;     // Avance del SL por delante de Banda 3.5 en Stage 1 (12 ticks)
                StagedStage2DistanceTicks                   = 40;     // Umbral de distancia para Stage 2 (≥ 40 ticks)
                StagedStage2SlAdvanceTicks                  = 20;     // Avance del SL por delante de Banda 3.5 en Stage 2 (20 ticks)
                Ticket4PlusSlAdvanceTicks                   = 12;     // Avance ceñido de SL por delante de Banda 3.5 en Tickets 4+ (12 ticks = blindaje de ganancias)
                Ticket4PlusTrailingSlDollars                = 20.0;   // v5.2: Trailing Stop Escudo para Relevos T4+ ($20 USD en MES = 16 ticks / $200 en ES)
                RelayMaxSlTicks                             = 0;      // v7.0: 0 = sin tope StopMarket intrabar (deja respirar relevos T2/T3)
                SlBufferTicks                               = 3;      // Colchón de respiro detrás de la Banda Media en Ticket 1 (3 ticks - v4.0 / v5.4 Estándar)
                EnableT1MfeLock                             = false;  // v7.0: false por defecto (T1 respira hasta Midline para cobrar los +48tk completos)
                T1MfeLock1TriggerTicks                      = 38;     // Nivel 1: al tocar +38 ticks ($47.50 MES), sube SL protector mínimo
                T1MfeLock1ProfitTicks                       = 4;      // Nivel 1: piso mínimo asegurado (+4 ticks = BE + colchón comisión)
                T1MfeLock2TriggerTicks                      = 42;     // Nivel 2: al tocar +42 ticks ($52.50 MES), blinda ganancia fuerte
                T1MfeLock2ProfitTicks                       = 20;     // Nivel 2: piso mínimo asegurado (+20 ticks = +$23.70 USD netos MES)

                // Switches A/B Nuevos (Mejora #1 y #2 — apagados por defecto = paridad 100% v7.0)
                EnableT1BlueBandMfeTrail                    = false;  // Mejora 1A: false por defecto (T1 respira hasta Midline)
                T1BlueBandMfeTriggerDollars                 = 35.0;   // Mejora 1A: MFE en $ USD para mudar SL de T1 a Banda Azul 1.75
                T1BlueBandBufferTicks                       = 1;      // Mejora 1A: Colchón en ticks detrás de Banda Azul 1.75
                EnableRelayOuterBandSl                      = false;  // Mejora 1B: false por defecto (T2/T3 en Banda Azul 1.75)
                RelayOuterBandBufferTicks                   = 1;      // Mejora 1B: Colchón en ticks detrás de Banda Grande 3.5
                EnableRelayMfeProtection                    = false;  // Mejora 1B: false por defecto (sin piso por MFE en T2/T3)
                RelayMfeTriggerDollars                      = 15.0;   // Mejora 1B: MFE en $ USD para activar piso SL en T2/T3 (mitad de $30)
                RelayMfeFloorDollars                        = 0.0;    // Mejora 1B: Piso SL en $ USD tras tocar MFE (0 = BE, -5 = máx -$5)
                EnableSecondaryT1ReducedTp                  = false;  // Mejora 2: false por defecto (todo T1 busca $60)
                SecondaryT1TpDollars                        = 40.0;   // Mejora 2: TP en $ USD para T1 secundarios dentro del mismo envión EMA 200

                // 09. Gestión de Seguridad y Cuarentena
                QuarantineMinutes                           = 0;      // v5.4: 0 min por defecto (Puerto 50% filtra estructuralmente sin ceguera por reloj)
                MaxCatastrophicStopTicks                    = 80;     // Stop de emergencia máximo absoluto (80 ticks = 20 pts = $100 MES / $1000 ES)

                // 10. Canales e Indicadores Técnicos
                KeltnerBigMult                              = 3.5;
                KeltnerSmallMult                            = 1.75;
                KeltnerPeriod                               = 52;
                EmaPeriod                                   = 200;

                // 11. Integración Automática Journal Web (Por defecto FALSE: solo lectura)
                OutputTab                                   = PrintTo.OutputTab1;
                EnableJournalExport                         = false;
                JournalEndpointUrl                          = "http://localhost:3000/api/ingest";
                JournalInboxPath                            = @"C:\Users\carlo\ProyectosCarlos\TradingJournalWeb\data\inbox";
            }
            else if (State == State.DataLoaded)
            {
                // Enrutar salidas Print() hacia la pestaña Output configurada (OutputTab1 por defecto)
                PrintTo = OutputTab;

                // Detección automática de instrumento Mini ES vs Micro MES
                isMicroInstrument = Instrument.MasterInstrument.Name.Contains("MES");

                // Reseteo de estados de campaña y cuarentena
                currentTicketNumber     = 0;
                lastCompletedTicket     = 0;
                waitingForNextRelay     = false;
                relayCheckBar           = -1;
                dumboQuarantineEndTime  = DateTime.MinValue;
                isWaveActive            = false;
                hasPriceBeenInsideChannel = false;
                t1MaxFavorableTicks     = 0.0;
                t1MfeLockStage          = 0;
                relayHardCapSlGlobal    = 0.0;
                lastReportedTradeCount  = (SystemPerformance != null && SystemPerformance.AllTrades != null) ? SystemPerformance.AllTrades.Count : 0;

                // Instanciación de Indicadores Técnicos en memoria
                keltnerBig   = KeltnerChannel(Close, KeltnerBigMult, KeltnerPeriod);
                keltnerSmall = KeltnerChannel(Close, KeltnerSmallMult, KeltnerPeriod);
                ema200       = EMA(Close, EmaPeriod);
                tema9        = TEMA(Close, TemaPeriod);

                // Configurar exportador de solo lectura (si ChartControl == null, auto-bloquea envío en Backtest)
                lastEma10tkBlockedBar         = -999;
                lastEma10tkBlockedDist        = 0.0;
                lastJournalExportedTradeCount = (SystemPerformance != null && SystemPerformance.AllTrades != null) ? SystemPerformance.AllTrades.Count : 0;
                activeCampaignTelemetry       = null;
                activeCampaignAutoTags    = new List<string>();
                activeCampaignContextNote = string.Empty;
                journalExporter.Configure(
                    EnableJournalExport,
                    JournalEndpointUrl,
                    JournalInboxPath,
                    Account,
                    ChartControl == null,
                    "Tick610_DumboES",
                    STRATEGY_VERSION,
                    Instrument != null ? Instrument.FullName : "MES",
                    BuildJournalSessionParameters(),
                    OutputTab);

                // En modo Backtest o Strategy Analyzer, se activa automáticamente
                if (ChartControl == null)
                {
                    isStrategyActive = true;
                    Print(string.Format("[EQUIPO DUMBO v{0}] Modo Headless (Strategy Analyzer / Backtest) detectado. Estrategia auto-activada.", STRATEGY_VERSION));
                }
            }
            else if (State == State.Historical)
            {
                lastReportedTradeCount = (SystemPerformance != null && SystemPerformance.AllTrades != null) ? SystemPerformance.AllTrades.Count : 0;
                lastJournalExportedTradeCount = lastReportedTradeCount;
                if (ChartControl != null && UserControlCollection != null)
                {
                    Dispatcher.InvokeAsync(() => { CreateWPFControls(); });
                }
            }
            else if (State == State.Transition)
            {
                lastJournalExportedTradeCount = (SystemPerformance != null && SystemPerformance.AllTrades != null) ? SystemPerformance.AllTrades.Count : 0;
            }
            else if (State == State.Terminated)
            {
                if (journalExporter != null)
                {
                    journalExporter.NotifyTerminated();
                }

                if (ChartControl != null && UserControlCollection != null)
                {
                    Dispatcher.InvokeAsync(() => { DisposeWPFControls(); });
                }
            }
        }
        #endregion

        #region Bucle Principal de Trading (OnBarUpdate)
        protected override void OnBarUpdate()
        {
            // Protección de datos suficientes
            if (CurrentBar < Math.Max(BarsRequiredToTrade, Math.Max(EmaPeriod, MinBarsEmaOpposite)))
                return;

            // Mejora #2: Al iniciar una nueva sesión RTH reiniciamos el conteo de envión EMA 200 del día previo
            if (Bars.IsFirstBarOfSession)
            {
                t1CountInLongAbyss = 0;
                t1CountInShortAbyss = 0;
            }

            // 1. ACTUALIZAR CONTADORES DE MERCADO
            UpdateMarketCounters();

            // Notificar reloj al exportador solo lectura (solo actúa en Realtime/Playback para detectar cambio de fecha)
            if (journalExporter != null)
                journalExporter.NotifyBarTime(Time[0], StartTime, ForceCloseTime, State == State.Realtime);

            // 2. FILTRO DE HORARIO RTH ESTRICTO
            int currentTime = ToTime(Time[0]);
            if (currentTime >= ForceCloseTime)
            {
                if (Position.MarketPosition != MarketPosition.Flat)
                {
                    ExitLong("Exit_Dumbo_ForceClose", "");
                    ExitShort("Exit_Dumbo_ForceClose", "");
                }
                else if (journalExporter != null)
                {
                    // Si hubo cierre forzoso a las 16:00 en la barra previa, exportar trade antes de sellar el día
                    ExportPendingDumboTradesForJournal();
                    journalExporter.NotifyForceCloseReached(Time[0], State == State.Realtime);
                }
                return;
            }

            // 3. RASTREO Y EVALUACIÓN DE TRADES CERRADOS
            VerificarCierreDeTrades();

            // 4. GESTIÓN DE POSICIÓN ABIERTA (TRAILING DINÁMICO DEL SL)
            if (Position.MarketPosition != MarketPosition.Flat)
            {
                GestionarPosicionAbierta();
                return; // Mientras esté en posición, no evalúa nuevas entradas
            }

            // 5. VERIFICACIÓN DE BOTÓN DE PÁNICO / PAUSA
            if (!isStrategyActive)
                return;

            // 6. FILTRO DE VENTANA OPERATIVA
            if (currentTime < StartTime || currentTime >= StopEntriesTime)
                return;

            // 7. FILTRO DE CUARENTENA DE SACIEDAD TRAS CAMPAÑA (10 MINUTOS)
            if (Time[0] < dumboQuarantineEndTime)
            {
                return;
            }

            // 8. EVALUACIÓN DE RELEVO EN EQUIPO (SI TICKET PREVIO COBRÓ TP)
            if (waitingForNextRelay)
            {
                // T2/T3 respetan RelayCooldownBars (3b); si MaxRelayTicket > 3 y va por T4+, espera RelayLateCooldownBars
                int reqCooldownBars = (lastCompletedTicket >= 3) ? RelayLateCooldownBars : RelayCooldownBars;
                if (CurrentBar - relayCheckBar >= reqCooldownBars)
                {
                    EvaluarSiguienteRelevo();
                }
                else if (lastCompletedTicket >= 3 && CurrentBar - relayCheckBar >= RelayCooldownBars && HasRelayReenteredChannel())
                {
                    // Evita retrasar el fin de ola cuando T4+ está en barras extra de enfriamiento y el precio vuelve al canal
                    CancelRelayWaveByChannelReentry();
                }
                return;
            }

            // 9. COOLDOWN TRAS ÚLTIMA SALIDA PARA TICKET 1
            if (CurrentBar - lastExitBar < CooldownBarsAfterExit)
                return;

            // 10. EVALUAR SEÑAL DE ENTRADA INICIAL: TICKET 1
            EvaluarEntradasTicket1();
        }
        #endregion

        #region Máquina de Estados: Relevos en Equipo (v3.0)

        // =================================================================================================
        // VERIFICAR CIERRE DE TRADES: Detecta si el trade cerró en TP Limit o en SL
        // =================================================================================================
        private void VerificarCierreDeTrades()
        {
            if (Position.MarketPosition == MarketPosition.Flat && SystemPerformance != null && SystemPerformance.AllTrades != null && SystemPerformance.AllTrades.Count > lastReportedTradeCount)
            {
                lastReportedTradeCount = SystemPerformance.AllTrades.Count;
                Trade lastTrade = SystemPerformance.AllTrades[SystemPerformance.AllTrades.Count - 1];
                string exitName = (lastTrade.Exit != null) ? lastTrade.Exit.Name : "";
                double pnl = lastTrade.ProfitCurrency;

                // Identificar si la salida fue por Take Profit oficial (v6.0 BUG-D1: NUNCA clasificar un SL positivo como TP)
                bool isTp = exitName.IndexOf("TP", StringComparison.OrdinalIgnoreCase) >= 0;

                if (isTp)
                {
                    lastCompletedTicket = currentTicketNumber;
                    lastExitBar = CurrentBar;

                    // v6.0 (MEJORA-D5): Si se configuró un tope máximo de relevo (ej. MaxRelayTicket = 3), cerrar la campaña limpiamente
                    if (MaxRelayTicket > 0 && currentTicketNumber >= MaxRelayTicket)
                    {
                        waitingForNextRelay = false;
                        isWaveActive = false;
                        relayDirection = MarketPosition.Flat;
                        PrintAndBuffer(string.Format("*************************************************************************************************************\n" +
                                            "{0} - [EQUIPO DUMBO v{1} | ¡META MÁXIMA T{2} ALCANZADA!] Ganancia: +{3:C2} USD.\n" +
                                            ">>> FIN DE CAMPAÑA CONFIGURADO (MaxRelayTicket={4}): Ola cerrada protegiendo ganancias en el bolsillo.\n" +
                                            "*************************************************************************************************************",
                            Time[0], STRATEGY_VERSION, currentTicketNumber, pnl, MaxRelayTicket));
                        ExportPendingDumboTradesForJournal(currentTicketNumber);
                        lastCompletedTicket = 0;
                        currentTicketNumber = 0;
                        hasPriceBeenInsideChannel = false;
                        return;
                    }

                    isWaveActive = true; // v5.0: La ola pasa a dominio exclusivo de los relevos
                    waitingForNextRelay = true;
                    relayCheckBar = CurrentBar;
                    relayDirection = (lastTrade.Entry != null) ? lastTrade.Entry.MarketPosition : MarketPosition.Flat;

                    int nextReqDist = (currentTicketNumber >= 3) ? RelayLateMinDistanceTicks : RelayMinDistanceTicks;
                    int nextReqCool = (currentTicketNumber >= 3) ? RelayLateCooldownBars : RelayCooldownBars;
                    PrintAndBuffer(string.Format("*************************************************************************************************************\n" +
                                        "{0} - [EQUIPO DUMBO v{1} | ¡PUM, COBRADO TICKET {2}!] Ganancia: +{3:C2} USD.\n" +
                                        ">>> POSTA EN MANO: Relevo T{4} acechando tras {7}b (Distancia ≥ {5}tk + TEMA 9 a favor | Cancelación si entra a {6}).\n" +
                                        "*************************************************************************************************************",
                        Time[0], STRATEGY_VERSION, currentTicketNumber, pnl, currentTicketNumber + 1, nextReqDist, GetTriggerBandName(), nextReqCool));

                    ExportPendingDumboTradesForJournal(currentTicketNumber);
                }
                else
                {
                    // Salida por Stop Loss
                    lastExitBar = CurrentBar;
                    waitingForNextRelay = false;
                    isWaveActive = false; // v5.0: Ola terminada

                    if (currentTicketNumber <= 1)
                    {
                        // FALLO DE PRIMER ENVIÓN: NO entra en cuarentena, sigue acechando nuevo T1 si el precio estuvo en canal
                        PrintAndBuffer(string.Format("*************************************************************************************************************\n" +
                                             "{0} - [EQUIPO DUMBO v{1} | FALLO PRIMER ENVIÓN (TICKET 1)] Salida por Stop Loss ({2:C2} USD).\n" +
                                             ">>> NO ENTRA EN CUARENTENA: Esperando {3} barras de enfriamiento para nuevo ciclo mientras EMA 200 siga en abismo.\n" +
                                             "*************************************************************************************************************",
                            Time[0], STRATEGY_VERSION, pnl, CooldownBarsAfterExit));
                        ExportPendingDumboTradesForJournal(currentTicketNumber);
                        lastCompletedTicket = 0;
                        currentTicketNumber = 0;
                        hasPriceBeenInsideChannel = false; // v5.2: Exige volver al puerto antes de nuevo intento
                    }
                    else
                    {
                        // TICKET SECUNDARIO (T2, T3, T4+) TOCÓ SL: ¡Fin de campaña y protección del botín!
                        dumboQuarantineEndTime = (QuarantineMinutes > 0) ? Time[0].AddMinutes(QuarantineMinutes) : DateTime.MinValue;
                        PrintAndBuffer(string.Format("*************************************************************************************************************\n" +
                                            "{0} - [EQUIPO DUMBO v{1} | ¡SL ALCANZADO EN RELEVO T{2}!] Salida: {3:C2} USD.\n" +
                                            ">>> FIN DE CAMPAÑA: Cuarentena {4} min (gobernado por barras). Ganancias acumuladas protegidas en el bolsillo.\n" +
                                            "*************************************************************************************************************",
                            Time[0], STRATEGY_VERSION, currentTicketNumber, pnl, QuarantineMinutes));
                        ExportPendingDumboTradesForJournal(currentTicketNumber);
                        lastCompletedTicket = 0;
                        currentTicketNumber = 0;
                        hasPriceBeenInsideChannel = false; // v5.2: Exige volver al puerto antes de nuevo intento
                    }
                }
            }
        }

        /// <summary>
        /// Verifica si el precio retrocedió y reingresó a la Banda Gatillo durante la espera de un relevo.
        /// </summary>
        private bool HasRelayReenteredChannel()
        {
            double triggerUpper = GetTriggerBandUpper(0);
            double triggerLower = GetTriggerBandLower(0);
            return (relayDirection == MarketPosition.Long && Low[0] <= triggerUpper) ||
                   (relayDirection == MarketPosition.Short && High[0] >= triggerLower);
        }

        /// <summary>
        /// Cierra de forma natural la ola de relevos cuando el precio vuelve al interior de la Banda Gatillo.
        /// </summary>
        private void CancelRelayWaveByChannelReentry()
        {
            dumboQuarantineEndTime = (QuarantineMinutes > 0) ? Time[0].AddMinutes(QuarantineMinutes) : DateTime.MinValue;
            waitingForNextRelay = false;
            isWaveActive = false; // Ola cerrada, se habilita la búsqueda de nuevo T1 cuando vuelva a salir
            Print(string.Format("*************************************************************************************************************\n" +
                                "{0} - [EQUIPO DUMBO v{1} | FIN NATURAL DE CAMPAÑA POR RELEVOS]\n" +
                                ">>> MOTIVO: El precio reingresó al interior de la {2}. Ola cerrada con ganancias protegidas en el bolsillo.\n" +
                                ">>> PISTOLA T1: Quedará habilitada para el próximo ciclo una vez cumpla sus requisitos desde el canal.\n" +
                                "*************************************************************************************************************",
                Time[0], STRATEGY_VERSION, GetTriggerBandName()));
            lastCompletedTicket = 0;
            currentTicketNumber = 0;
            hasPriceBeenInsideChannel = false; // v5.2: Exige volver al puerto antes de nuevo intento
        }

        // =================================================================================================
        // EVALUAR SIGUIENTE RELEVO (v5.0): Paciencia Activa durante toda la Ola
        // Respeta 3 barras de descanso inicial tras TP. Luego espera pacientemente mientras el precio
        // siga por fuera de la Banda Gatillo. SOLO se cancela si el precio reingresa al interior del canal.
        // =================================================================================================
        private void EvaluarSiguienteRelevo()
        {
            int nextTicket = lastCompletedTicket + 1;
            int reqDistance = (lastCompletedTicket >= 3) ? RelayLateMinDistanceTicks : RelayMinDistanceTicks;

            double triggerUpper = GetTriggerBandUpper(0);
            double triggerLower = GetTriggerBandLower(0);

            // CONDICIÓN DE CANCELACIÓN NATURAL (v5.0):
            // La campaña de relevos SOLO termina si el precio retrocede profundamente y reingresa al canal.
            if (HasRelayReenteredChannel())
            {
                CancelRelayWaveByChannelReentry();
                return;
            }

            double currentDist = 0.0;
            bool distanceOk = false;
            bool emaOk = false;
            bool temaOk = false;

            if (relayDirection == MarketPosition.Long)
            {
                currentDist = (Close[0] - triggerUpper) / TickSize;
                distanceOk  = currentDist >= reqDistance;
                emaOk       = !RequireEmaSlope  || (ema200[0] >= ema200[EmaSlopeLookback]);
                temaOk      = !RequireTemaSlope || (tema9[0] > tema9[1] && tema9[0] > tema9[TemaSlopeLookback]);
            }
            else if (relayDirection == MarketPosition.Short)
            {
                currentDist = (triggerLower - Close[0]) / TickSize;
                distanceOk  = currentDist >= reqDistance;
                emaOk       = !RequireEmaSlope  || (ema200[0] <= ema200[EmaSlopeLookback]);
                temaOk      = !RequireTemaSlope || (tema9[0] < tema9[1] && tema9[0] < tema9[TemaSlopeLookback]);
            }

            // RELEVO v5.0: Si la inercia volvió a su cauce, ¡dispara el relevo con TP rápido y SL ceñido!
            if (distanceOk && emaOk && temaOk)
            {
                EjecutarRelevo(nextTicket, relayDirection, currentDist);
                waitingForNextRelay = false;
            }
            else
            {
                // Paciencia Activa: Sigue esperando barra tras barra sin límite arbitrario mientras esté afuera
                return;
            }
        }

        // =================================================================================================
        // EJECUTAR RELEVO QUIRÚRGICO (TICKETS 2, 3, 4+) CON SL ESCALONADO OPCIÓN B
        // =================================================================================================
        private void EjecutarRelevo(int ticketNumber, MarketPosition direction, double currentDist)
        {
            currentTicketNumber = ticketNumber;
            entryPriceGlobal = Close[0];
            entryBarGlobal = CurrentBar;
            relayHardCapSlGlobal = 0.0;
            relayUseOuterBandSl = false;
            relayMaxFavorableTicks = 0.0;
            relayMfeFloorActive = false;

            // Determinar meta de Take Profit según el ticket
            double targetDollars = (ticketNumber <= 3) ? Ticket23TpDollars : Ticket4PlusTpDollars;
            double effectiveTargetDollars = GetEffectiveDollars(targetDollars);
            double tpTicks = Math.Round(DollarsToTicks(targetDollars));

            // DETERMINAR STOP LOSS PARA RELEVOS (v5.1: T2/T3 en Línea Azul o Banda 3.5 por Switch | T4+ Trailing Escudo $20)
            string stagedDetail = "";
            int slTicksT4 = 0;
            if (ticketNumber >= 4)
            {
                // Ticket 4 en adelante (v5.1): Trailing Escudo a distancia fija en dólares
                double effectiveSlDollars = GetEffectiveDollars(Ticket4PlusTrailingSlDollars);
                slTicksT4 = (int)Math.Round(DollarsToTicks(Ticket4PlusTrailingSlDollars));
                stagedDetail = string.Format("Trailing Escudo -${0:F0} USD ({1}tk)", effectiveSlDollars, slTicksT4);
            }
            else if (EnableRelayOuterBandSl
                     && (direction == MarketPosition.Long ? (entryPriceGlobal > keltnerBig.Upper[0]) : (entryPriceGlobal < keltnerBig.Lower[0])))
            {
                // Mejora 1B: Si T2/T3 nace afuera de Banda Grande 3.5, ancla ahí su SL desde la apertura
                relayUseOuterBandSl = true;
                stagedDetail = string.Format("En Banda Grande 3.5 (±{0}tk, Switch 11)", RelayOuterBandBufferTicks);
            }
            else
            {
                // Tickets 2 y 3 estándar: SL anclado directamente en la Línea Azul (Banda Gatillo) con 1 tick de respiro
                stagedDetail = string.Format("En {0} (Respiro Estructural)", GetTriggerBandName());
            }

            double triggerUpper = GetTriggerBandUpper(0);
            double triggerLower = GetTriggerBandLower(0);

            if (direction == MarketPosition.Long)
            {
                currentTpPriceGlobal = Instrument.MasterInstrument.RoundToTickSize(entryPriceGlobal + (tpTicks * TickSize));
                if (ticketNumber >= 4)
                {
                    // T4+: SL Inicial a slTicksT4 por debajo de la entrada
                    currentSlPriceGlobal = Instrument.MasterInstrument.RoundToTickSize(entryPriceGlobal - (slTicksT4 * TickSize));
                }
                else
                {
                    // T2 y T3: Banda Grande 3.5 (si aplica Switch 11) o Banda Gatillo Superior - 1 tick
                    double anchorSl = relayUseOuterBandSl
                        ? (keltnerBig.Upper[0] - (RelayOuterBandBufferTicks * TickSize))
                        : (triggerUpper - (1 * TickSize));
                    currentSlPriceGlobal = Instrument.MasterInstrument.RoundToTickSize(anchorSl);
                    if (RelayMaxSlTicks > 0)
                    {
                        relayHardCapSlGlobal = Instrument.MasterInstrument.RoundToTickSize(entryPriceGlobal - (RelayMaxSlTicks * TickSize));
                        currentSlPriceGlobal = Math.Max(currentSlPriceGlobal, relayHardCapSlGlobal);
                    }
                }

                // Stop Catastrófico de Seguridad
                currentSlPriceGlobal = Math.Max(currentSlPriceGlobal, entryPriceGlobal - (MaxCatastrophicStopTicks * TickSize));

                string entryName = string.Format("Dumbo_Long_T{0}", ticketNumber);
                string exitName  = string.Format("Exit_Dumbo_TP_T{0}", ticketNumber);

                EnterLong(Contracts, entryName);
                ExitLongLimit(Contracts, currentTpPriceGlobal, exitName, entryName);
                SubmitRelayCapStopOrder(true, ticketNumber, entryName);

                if (journalExporter != null) journalExporter.BeginCampaignCapture();
                PrintAndBuffer(string.Format("*************************************************************************************************************\n" +
                                    "{0} - [EQUIPO DUMBO v{1} | ¡PASÓ EL TESTIGO! RELEVO ALCISTA T{2} DISPARADO]\n" +
                                    ">>> DETALLE: Entrada: {3:F2} | TP Limit: {4:F2} (+${5:F0} USD / {6}tk) | SL Escalonado: {7:F2} [{8}] | Distancia: +{9:F1}tk\n" +
                                    "*************************************************************************************************************",
                    Time[0], STRATEGY_VERSION, ticketNumber, entryPriceGlobal, currentTpPriceGlobal, effectiveTargetDollars, tpTicks, currentSlPriceGlobal, stagedDetail, currentDist));
                CaptureDumboEntrySnapshot(ticketNumber, MarketPosition.Long, currentDist, 0.0, 0.0, 0.0, Math.Abs(entryPriceGlobal - currentSlPriceGlobal) / TickSize, 0);
            }
            else if (direction == MarketPosition.Short)
            {
                currentTpPriceGlobal = Instrument.MasterInstrument.RoundToTickSize(entryPriceGlobal - (tpTicks * TickSize));
                if (ticketNumber >= 4)
                {
                    // T4+: SL Inicial a slTicksT4 por encima de la entrada (Trailing Escudo de $10 USD)
                    currentSlPriceGlobal = Instrument.MasterInstrument.RoundToTickSize(entryPriceGlobal + (slTicksT4 * TickSize));
                }
                else
                {
                    // T2 y T3: Banda Grande 3.5 (si aplica Switch 11) o Banda Gatillo Inferior + 1 tick
                    double anchorSl = relayUseOuterBandSl
                        ? (keltnerBig.Lower[0] + (RelayOuterBandBufferTicks * TickSize))
                        : (triggerLower + (1 * TickSize));
                    currentSlPriceGlobal = Instrument.MasterInstrument.RoundToTickSize(anchorSl);
                    if (RelayMaxSlTicks > 0)
                    {
                        relayHardCapSlGlobal = Instrument.MasterInstrument.RoundToTickSize(entryPriceGlobal + (RelayMaxSlTicks * TickSize));
                        currentSlPriceGlobal = Math.Min(currentSlPriceGlobal, relayHardCapSlGlobal);
                    }
                }

                // Stop Catastrófico de Seguridad
                currentSlPriceGlobal = Math.Min(currentSlPriceGlobal, entryPriceGlobal + (MaxCatastrophicStopTicks * TickSize));

                string entryName = string.Format("Dumbo_Short_T{0}", ticketNumber);
                string exitName  = string.Format("Exit_Dumbo_TP_T{0}", ticketNumber);

                EnterShort(Contracts, entryName);
                ExitShortLimit(Contracts, currentTpPriceGlobal, exitName, entryName);
                SubmitRelayCapStopOrder(false, ticketNumber, entryName);

                if (journalExporter != null) journalExporter.BeginCampaignCapture();
                PrintAndBuffer(string.Format("*************************************************************************************************************\n" +
                                    "{0} - [EQUIPO DUMBO v{1} | ¡PASÓ EL TESTIGO! RELEVO BAJISTA T{2} DISPARADO]\n" +
                                    ">>> DETALLE: Entrada: {3:F2} | TP Limit: {4:F2} (+${5:F0} USD / {6}tk) | SL Escalonado: {7:F2} [{8}] | Distancia: +{9:F1}tk\n" +
                                    "*************************************************************************************************************",
                    Time[0], STRATEGY_VERSION, ticketNumber, entryPriceGlobal, currentTpPriceGlobal, effectiveTargetDollars, tpTicks, currentSlPriceGlobal, stagedDetail, currentDist));
                CaptureDumboEntrySnapshot(ticketNumber, MarketPosition.Short, currentDist, 0.0, 0.0, 0.0, Math.Abs(currentSlPriceGlobal - entryPriceGlobal) / TickSize, 0);
            }
        }

        // =================================================================================================
        // EVALUACIÓN DE ENTRADAS PARA TICKET 1 (v5.0): Disparador Exclusivo de Salida de Puerto
        // Prohibido disparar si la ola de relevos sigue activa (isWaveActive) o si el precio no estuvo en canal.
        // =================================================================================================
        private void EvaluarEntradasTicket1()
        {
            // REGLA DE ORO v5.0: Si hay una ola de relevos activa, T1 está BLOQUEADO.
            if (isWaveActive)
                return;

            // REGLA DE PUERTO v5.0: El precio debió haber estado físicamente adentro del canal
            if (!hasPriceBeenInsideChannel)
                return;

            // === 1. TICKET 1 LONG (DESPEGUE ALCISTA) ===
            if (floatingBarsLongCount >= FloatingBarsRequired)
            {
                // REGLA v3.3 (PAUSA TÁCTICA DE CONFIRMACIÓN SI EL PRECIO ESPERÓ A LA EMA):
                if (floatingBarsLongCount > FloatingBarsRequired && barsEmaBelowOppositeCount == MinBarsEmaOpposite)
                {
                    Print(string.Format("{0} - [EQUIPO DUMBO v{1} | PAUSA TÁCTICA T1 LONG] EMA 200 completó {2}b con precio ya flotando ({3}b). Esperando 1 barra de confirmación...",
                        Time[0], STRATEGY_VERSION, MinBarsEmaOpposite, floatingBarsLongCount));
                    return;
                }

                double separationTicks = (Close[0] - GetTriggerBandUpper(0)) / TickSize;
                double temaSlope = (tema9[0] - tema9[TemaSlopeLookback]) / TemaSlopeLookback;
                double emaSlope = (ema200[0] - ema200[EmaSlopeLookback]);
                // v5.31: Distancia en ticks de la EMA 200 por debajo de la banda externa inferior del Canal Grande (3.5 ATR)
                double emaDistFromBigBandTicks = (keltnerBig.Lower[0] - ema200[0]) / TickSize;
                bool temaWithinCap = (T1MaxTemaSlope <= 0.0) || (temaSlope < T1MaxTemaSlope);
                bool triggerCandleOk = !RequireT1TriggerCandleColor || (Close[0] > Open[0]);

                if (separationTicks >= MinSeparationFromBand35Ticks
                    && barsEmaBelowOppositeCount >= MinBarsEmaOpposite
                    && (!RequireEmaSlope || (ema200[0] >= ema200[EmaSlopeLookback]))
                    && (!RequireTemaSlope || (tema9[0] > tema9[1] && tema9[0] > tema9[TemaSlopeLookback])))
                {
                    if (!triggerCandleOk)
                    {
                        PrintAndBuffer(string.Format("{0} - [EQUIPO DUMBO v{1} | BLOQUEO VELA CONTRA T1 LONG] Barra gatillo cerró roja ({2:F2} <= {3:F2}).",
                            Time[0], STRATEGY_VERSION, Close[0], Open[0]));
                        return;
                    }
                    if (!temaWithinCap)
                    {
                        PrintAndBuffer(string.Format("{0} - [EQUIPO DUMBO v{1} | BLOQUEO CLÍMAX TEMA9 T1 LONG] Velocidad TEMA9 ({2:F2}tk/b) >= Techo ({3:F2}).",
                            Time[0], STRATEGY_VERSION, temaSlope, T1MaxTemaSlope));
                        return;
                    }
                    if (emaDistFromBigBandTicks < MinEmaDistanceFromBigBandTicks)
                    {
                        lastEma10tkBlockedBar  = CurrentBar;
                        lastEma10tkBlockedDist = emaDistFromBigBandTicks;
                        PrintAndBuffer(string.Format("{0} - [EQUIPO DUMBO v{1} | BLOQUEO EMA200 T1 LONG] Distancia EMA200 a Banda 3.5 Inferior ({2:F1}tk) < Mínimo ({3:F1}tk).",
                            Time[0], STRATEGY_VERSION, emaDistFromBigBandTicks, MinEmaDistanceFromBigBandTicks));
                        return;
                    }

                    hasPriceBeenInsideChannel = false; // Se consume el boleto de salida de puerto
                    EjecutarTicket1Long(separationTicks, temaSlope, emaSlope, emaDistFromBigBandTicks);
                    return;
                }
            }

            // === 2. TICKET 1 SHORT (DESPEGUE BAJISTA) ===
            if (floatingBarsShortCount >= FloatingBarsRequired)
            {
                // REGLA v3.3 (PAUSA TÁCTICA DE CONFIRMACIÓN SI EL PRECIO ESPERÓ A LA EMA):
                if (floatingBarsShortCount > FloatingBarsRequired && barsEmaAboveOppositeCount == MinBarsEmaOpposite)
                {
                    Print(string.Format("{0} - [EQUIPO DUMBO v{1} | PAUSA TÁCTICA T1 SHORT] EMA 200 completó {2}b con precio ya flotando ({3}b). Esperando 1 barra de confirmación...",
                        Time[0], STRATEGY_VERSION, MinBarsEmaOpposite, floatingBarsShortCount));
                    return;
                }

                double separationTicks = (GetTriggerBandLower(0) - Close[0]) / TickSize;
                double temaSlope = (tema9[TemaSlopeLookback] - tema9[0]) / TemaSlopeLookback;
                double emaSlope = (ema200[EmaSlopeLookback] - ema200[0]);
                // v5.31: Distancia en ticks de la EMA 200 por encima de la banda externa superior del Canal Grande (3.5 ATR)
                double emaDistFromBigBandTicks = (ema200[0] - keltnerBig.Upper[0]) / TickSize;
                bool temaWithinCap = (T1MaxTemaSlope <= 0.0) || (temaSlope < T1MaxTemaSlope);
                bool triggerCandleOk = !RequireT1TriggerCandleColor || (Close[0] < Open[0]);

                if (separationTicks >= MinSeparationFromBand35Ticks
                    && barsEmaAboveOppositeCount >= MinBarsEmaOpposite
                    && (!RequireEmaSlope || (ema200[0] <= ema200[EmaSlopeLookback]))
                    && (!RequireTemaSlope || (tema9[0] < tema9[1] && tema9[0] < tema9[TemaSlopeLookback])))
                {
                    if (!triggerCandleOk)
                    {
                        PrintAndBuffer(string.Format("{0} - [EQUIPO DUMBO v{1} | BLOQUEO VELA CONTRA T1 SHORT] Barra gatillo cerró verde ({2:F2} >= {3:F2}).",
                            Time[0], STRATEGY_VERSION, Close[0], Open[0]));
                        return;
                    }
                    if (!temaWithinCap)
                    {
                        PrintAndBuffer(string.Format("{0} - [EQUIPO DUMBO v{1} | BLOQUEO CLÍMAX TEMA9 T1 SHORT] Velocidad TEMA9 ({2:F2}tk/b) >= Techo ({3:F2}).",
                            Time[0], STRATEGY_VERSION, temaSlope, T1MaxTemaSlope));
                        return;
                    }
                    if (emaDistFromBigBandTicks < MinEmaDistanceFromBigBandTicks)
                    {
                        lastEma10tkBlockedBar  = CurrentBar;
                        lastEma10tkBlockedDist = emaDistFromBigBandTicks;
                        PrintAndBuffer(string.Format("{0} - [EQUIPO DUMBO v{1} | BLOQUEO EMA200 T1 SHORT] Distancia EMA200 a Banda 3.5 Superior ({2:F1}tk) < Mínimo ({3:F1}tk).",
                            Time[0], STRATEGY_VERSION, emaDistFromBigBandTicks, MinEmaDistanceFromBigBandTicks));
                        return;
                    }

                    hasPriceBeenInsideChannel = false; // Se consume el boleto de salida de puerto
                    EjecutarTicket1Short(separationTicks, temaSlope, emaSlope, emaDistFromBigBandTicks);
                    return;
                }
            }
        }

        // =================================================================================================
        // EJECUCIÓN TICKET 1 LONG
        // =================================================================================================
        private void EjecutarTicket1Long(double separationTicks, double temaSlope, double emaSlope, double emaDistFromBigBandTicks)
        {
            currentTicketNumber = 1;
            entryPriceGlobal = Close[0];
            entryBarGlobal = CurrentBar;
            t1MaxFavorableTicks = 0.0;
            t1MfeLockStage = 0;
            t1BlueBandTrailActive = false;

            t1CountInLongAbyss++;
            bool useSecondaryTp = EnableSecondaryT1ReducedTp && (t1CountInLongAbyss >= 2);
            double chosenTpDollars = useSecondaryTp ? SecondaryT1TpDollars : Ticket1TpDollars;
            double effectiveTpDollars = GetEffectiveDollars(chosenTpDollars);
            double tpTicks = Math.Round(DollarsToTicks(chosenTpDollars));
            currentTpPriceGlobal = Instrument.MasterInstrument.RoundToTickSize(entryPriceGlobal + (tpTicks * TickSize));

            // SL Clásico en Banda Media (Línea Blanca - SlBufferTicks) para permitir respiro estructural al despegue
            currentSlPriceGlobal = Instrument.MasterInstrument.RoundToTickSize(keltnerBig.Midline[0] - (SlBufferTicks * TickSize));
            currentSlPriceGlobal = Math.Max(currentSlPriceGlobal, entryPriceGlobal - (MaxCatastrophicStopTicks * TickSize));

            EnterLong(Contracts, "Dumbo_Long_T1");
            ExitLongLimit(Contracts, currentTpPriceGlobal, "Exit_Dumbo_TP_T1", "Dumbo_Long_T1");

            if (journalExporter != null) journalExporter.BeginCampaignCapture();
            PrintAndBuffer(string.Format("*************************************************************************************************************\n" +
                                "{0} - [EQUIPO DUMBO v{1} | ¡DESPEGUE TICKET 1 ALCISTA DISPARADO! (Envión #{18})] Separación: +{2:F1}tk (mín {3}tk).\n" +
                                ">>> DETALLE: Entrada: {4:F2} | TP Limit: {5:F2} (+${6:F0} USD / {7}tk) | SL Midline: {8:F2} (Banda Media -{9}tk) | Gatillo: " + GetTriggerBandName() + " | EMA200 Abismo: {10}b (Dist Banda 3.5: {17:F1}tk)\n" +
                                ">>> AUDITORÍA TEMA 9: [tema9[0]: {11:F2} | tema9[1]: {12:F2} | tema9[{13}]: {14:F2} | Slope: {15:F2}tk | RequireTemaSlope: {16}]\n" +
                                "*************************************************************************************************************",
                Time[0], STRATEGY_VERSION, separationTicks, MinSeparationFromBand35Ticks, entryPriceGlobal, currentTpPriceGlobal, effectiveTpDollars, tpTicks, currentSlPriceGlobal, SlBufferTicks, barsEmaBelowOppositeCount,
                tema9[0], tema9[1], TemaSlopeLookback, tema9[TemaSlopeLookback], temaSlope, RequireTemaSlope, emaDistFromBigBandTicks, t1CountInLongAbyss));
            CaptureDumboEntrySnapshot(1, MarketPosition.Long, separationTicks, emaDistFromBigBandTicks, emaSlope, temaSlope, Math.Abs(entryPriceGlobal - currentSlPriceGlobal) / TickSize, barsEmaBelowOppositeCount);
        }

        // =================================================================================================
        // EJECUCIÓN TICKET 1 SHORT
        // =================================================================================================
        private void EjecutarTicket1Short(double separationTicks, double temaSlope, double emaSlope, double emaDistFromBigBandTicks)
        {
            currentTicketNumber = 1;
            entryPriceGlobal = Close[0];
            entryBarGlobal = CurrentBar;
            t1MaxFavorableTicks = 0.0;
            t1MfeLockStage = 0;
            t1BlueBandTrailActive = false;

            t1CountInShortAbyss++;
            bool useSecondaryTp = EnableSecondaryT1ReducedTp && (t1CountInShortAbyss >= 2);
            double chosenTpDollars = useSecondaryTp ? SecondaryT1TpDollars : Ticket1TpDollars;
            double effectiveTpDollars = GetEffectiveDollars(chosenTpDollars);
            double tpTicks = Math.Round(DollarsToTicks(chosenTpDollars));
            currentTpPriceGlobal = Instrument.MasterInstrument.RoundToTickSize(entryPriceGlobal - (tpTicks * TickSize));

            // SL Clásico en Banda Media (Línea Blanca + SlBufferTicks) para permitir respiro estructural al despegue
            currentSlPriceGlobal = Instrument.MasterInstrument.RoundToTickSize(keltnerBig.Midline[0] + (SlBufferTicks * TickSize));
            currentSlPriceGlobal = Math.Min(currentSlPriceGlobal, entryPriceGlobal + (MaxCatastrophicStopTicks * TickSize));

            EnterShort(Contracts, "Dumbo_Short_T1");
            ExitShortLimit(Contracts, currentTpPriceGlobal, "Exit_Dumbo_TP_T1", "Dumbo_Short_T1");

            if (journalExporter != null) journalExporter.BeginCampaignCapture();
            PrintAndBuffer(string.Format("*************************************************************************************************************\n" +
                                "{0} - [EQUIPO DUMBO v{1} | ¡DESPEGUE TICKET 1 BAJISTA DISPARADO! (Envión #{18})] Separación: +{2:F1}tk (mín {3}tk).\n" +
                                ">>> DETALLE: Entrada: {4:F2} | TP Limit: {5:F2} (+${6:F0} USD / {7}tk) | SL Midline: {8:F2} (Banda Media +{9}tk) | Gatillo: " + GetTriggerBandName() + " | EMA200 Abismo: {10}b (Dist Banda 3.5: {17:F1}tk)\n" +
                                ">>> AUDITORÍA TEMA 9: [tema9[0]: {11:F2} | tema9[1]: {12:F2} | tema9[{13}]: {14:F2} | Slope: {15:F2}tk | RequireTemaSlope: {16}]\n" +
                                "*************************************************************************************************************",
                Time[0], STRATEGY_VERSION, separationTicks, MinSeparationFromBand35Ticks, entryPriceGlobal, currentTpPriceGlobal, effectiveTpDollars, tpTicks, currentSlPriceGlobal, SlBufferTicks, barsEmaAboveOppositeCount,
                tema9[0], tema9[1], TemaSlopeLookback, tema9[TemaSlopeLookback], temaSlope, RequireTemaSlope, emaDistFromBigBandTicks, t1CountInShortAbyss));
            CaptureDumboEntrySnapshot(1, MarketPosition.Short, separationTicks, emaDistFromBigBandTicks, emaSlope, temaSlope, Math.Abs(currentSlPriceGlobal - entryPriceGlobal) / TickSize, barsEmaAboveOppositeCount);
        }

        // =================================================================================================
        // GESTIÓN DE POSICIÓN ABIERTA (TRAILING DINÁMICO DE STOP LOSS + CANDADO MFE T1)
        // =================================================================================================
        private void GestionarPosicionAbierta()
        {
            if (CurrentBar <= entryBarGlobal)
                return;

            string entryName = (Position.MarketPosition == MarketPosition.Long)
                ? string.Format("Dumbo_Long_T{0}", currentTicketNumber)
                : string.Format("Dumbo_Short_T{0}", currentTicketNumber);

            string slExitName = string.Format("Exit_Dumbo_SL_T{0}", currentTicketNumber);
            string tpExitName = string.Format("Exit_Dumbo_TP_T{0}", currentTicketNumber);

            if (Position.MarketPosition == MarketPosition.Long)
            {
                // Re-asegurar orden Limit en el libro
                ExitLongLimit(Contracts, currentTpPriceGlobal, tpExitName, entryName);

                // Trailing dinámico del SL
                double candidateSl = 0.0;
                bool slUpgradedByMfeThisBar = false;
                if (currentTicketNumber == 1)
                {
                    // Ticket 1: Trailing dinámico (Midline o Banda Azul 1.75 por Switch 1A) + Candado MFE opcional
                    candidateSl = ComputeT1CandidateSl(true, out slUpgradedByMfeThisBar);
                }
                else if (currentTicketNumber >= 4)
                {
                    // Tickets 4+ (v5.1): Trailing Escudo persiguiendo al máximo de la barra a distancia fija en dólares
                    double slTicks = Math.Round(DollarsToTicks(Ticket4PlusTrailingSlDollars));
                    candidateSl = Instrument.MasterInstrument.RoundToTickSize(High[0] - (slTicks * TickSize));
                }
                else
                {
                    // Tickets 2 y 3: Banda Grande 3.5 (si aplica Switch 11) o Banda Gatillo + piso MFE opcional (Switch 13)
                    candidateSl = ComputeRelay23CandidateSl(true, out slUpgradedByMfeThisBar);
                }

                if (candidateSl > currentSlPriceGlobal)
                {
                    currentSlPriceGlobal = candidateSl;
                }

                // Salida por SL (en la barra donde sube el candado MFE, valida Close[0] para no activar un Low[0] previo al pico)
                if (Close[0] <= currentSlPriceGlobal || (!slUpgradedByMfeThisBar && Low[0] <= currentSlPriceGlobal))
                {
                    PrintAndBuffer(string.Format("{0} - [EQUIPO DUMBO v{1} | SL ALCANZADO] Long T{2} cerrado a {3:F2} (Nivel SL: {4:F2})",
                        Time[0], STRATEGY_VERSION, currentTicketNumber, Close[0], currentSlPriceGlobal));
                    ExitLong(slExitName, entryName);
                }
                else
                {
                    SubmitRelayCapStopOrder(true, currentTicketNumber, entryName);
                }
            }
            else if (Position.MarketPosition == MarketPosition.Short)
            {
                // Re-asegurar orden Limit en el libro
                ExitShortLimit(Contracts, currentTpPriceGlobal, tpExitName, entryName);

                // Trailing dinámico del SL
                double candidateSl = 0.0;
                bool slUpgradedByMfeThisBar = false;
                if (currentTicketNumber == 1)
                {
                    // Ticket 1: Trailing dinámico (Midline o Banda Azul 1.75 por Switch 1A) + Candado MFE opcional
                    candidateSl = ComputeT1CandidateSl(false, out slUpgradedByMfeThisBar);
                }
                else if (currentTicketNumber >= 4)
                {
                    // Tickets 4+ (v5.1): Trailing Escudo persiguiendo al mínimo de la barra a distancia fija en dólares
                    double slTicks = Math.Round(DollarsToTicks(Ticket4PlusTrailingSlDollars));
                    candidateSl = Instrument.MasterInstrument.RoundToTickSize(Low[0] + (slTicks * TickSize));
                }
                else
                {
                    // Tickets 2 y 3: Banda Grande 3.5 (si aplica Switch 11) o Banda Gatillo + piso MFE opcional (Switch 13)
                    candidateSl = ComputeRelay23CandidateSl(false, out slUpgradedByMfeThisBar);
                }

                if (candidateSl < currentSlPriceGlobal)
                {
                    currentSlPriceGlobal = candidateSl;
                }

                // Salida por SL (en la barra donde sube el candado MFE, valida Close[0] para no activar un High[0] previo al pico)
                if (Close[0] >= currentSlPriceGlobal || (!slUpgradedByMfeThisBar && High[0] >= currentSlPriceGlobal))
                {
                    PrintAndBuffer(string.Format("{0} - [EQUIPO DUMBO v{1} | SL ALCANZADO] Short T{2} cerrado a {3:F2} (Nivel SL: {4:F2})",
                        Time[0], STRATEGY_VERSION, currentTicketNumber, Close[0], currentSlPriceGlobal));
                    ExitShort(slExitName, entryName);
                }
                else
                {
                    SubmitRelayCapStopOrder(false, currentTicketNumber, entryName);
                }
            }
        }

        // =================================================================================================
        // STOP MARKET INTRABAR PARA RELEVOS T2/T3 (v6.1 MEJORA-D2): Frena latigazos antes del cierre de barra
        // =================================================================================================
        private void SubmitRelayCapStopOrder(bool isLong, int ticketNumber, string entryName)
        {
            if (ticketNumber < 2 || ticketNumber > 3 || RelayMaxSlTicks <= 0 || relayHardCapSlGlobal <= 0.0)
                return;

            string slCapExitName = string.Format("Exit_Dumbo_SL_T{0}_Cap", ticketNumber);
            if (isLong)
            {
                if (Close[0] > relayHardCapSlGlobal)
                    ExitLongStopMarket(0, true, Contracts, relayHardCapSlGlobal, slCapExitName, entryName);
            }
            else
            {
                if (Close[0] < relayHardCapSlGlobal)
                    ExitShortStopMarket(0, true, Contracts, relayHardCapSlGlobal, slCapExitName, entryName);
            }
        }

        // =================================================================================================
        // HELPERS DE TRAILING SL Y CONVERSIÓN EN $ USD (Mejora #1A T1->Banda Azul | Mejora #1B T2/T3)
        // =================================================================================================
        private double DollarsToTicks(double mesBaseDollars)
        {
            double dollarPerTickAllContracts = Contracts * Instrument.MasterInstrument.PointValue * TickSize;
            return (dollarPerTickAllContracts > 0.0) ? (GetEffectiveDollars(mesBaseDollars) / dollarPerTickAllContracts) : 0.0;
        }

        private double ComputeT1CandidateSl(bool isLong, out bool upgradedThisBar)
        {
            upgradedThisBar = false;
            double barMfeTicks = isLong ? ((High[0] - entryPriceGlobal) / TickSize) : ((entryPriceGlobal - Low[0]) / TickSize);
            if (barMfeTicks > t1MaxFavorableTicks)
                t1MaxFavorableTicks = barMfeTicks;

            double baseSl = isLong
                ? Instrument.MasterInstrument.RoundToTickSize(keltnerBig.Midline[0] - (SlBufferTicks * TickSize))
                : Instrument.MasterInstrument.RoundToTickSize(keltnerBig.Midline[0] + (SlBufferTicks * TickSize));

            // Mejora #1A: Cuando T1 supera el MFE en $ USD configurado, muda el trailing SL de Midline a Banda Azul 1.75
            if (EnableT1BlueBandMfeTrail)
            {
                double triggerTicks = DollarsToTicks(T1BlueBandMfeTriggerDollars);
                if (!t1BlueBandTrailActive && t1MaxFavorableTicks >= triggerTicks)
                {
                    t1BlueBandTrailActive = true;
                    double jumpSl = isLong
                        ? Instrument.MasterInstrument.RoundToTickSize(keltnerSmall.Upper[0] - (T1BlueBandBufferTicks * TickSize))
                        : Instrument.MasterInstrument.RoundToTickSize(keltnerSmall.Lower[0] + (T1BlueBandBufferTicks * TickSize));
                    bool improves = isLong ? (jumpSl > currentSlPriceGlobal) : (jumpSl < currentSlPriceGlobal);
                    if (improves)
                        upgradedThisBar = true;

                    PrintAndBuffer(string.Format("{0} - [EQUIPO DUMBO v{1} | SALTO SL T1 A BANDA AZUL ({2})] MFE {3:F1}tk >= {4:F1}tk (${5:F0}) -> SL pasa de Midline a Banda Azul 1.75 ({6:F2}).",
                        Time[0], STRATEGY_VERSION, isLong ? "LONG" : "SHORT", t1MaxFavorableTicks, triggerTicks, GetEffectiveDollars(T1BlueBandMfeTriggerDollars), jumpSl));
                }

                if (t1BlueBandTrailActive)
                {
                    double blueSl = isLong
                        ? Instrument.MasterInstrument.RoundToTickSize(keltnerSmall.Upper[0] - (T1BlueBandBufferTicks * TickSize))
                        : Instrument.MasterInstrument.RoundToTickSize(keltnerSmall.Lower[0] + (T1BlueBandBufferTicks * TickSize));
                    baseSl = isLong ? Math.Max(baseSl, blueSl) : Math.Min(baseSl, blueSl);
                }
            }

            bool lockUpgraded;
            double finalSl = ApplyT1MfeLock(isLong, baseSl, out lockUpgraded);
            if (lockUpgraded)
                upgradedThisBar = true;
            return finalSl;
        }

        private double ComputeRelay23CandidateSl(bool isLong, out bool upgradedThisBar)
        {
            upgradedThisBar = false;
            double bandSl = relayUseOuterBandSl
                ? (isLong
                    ? Instrument.MasterInstrument.RoundToTickSize(keltnerBig.Upper[0] - (RelayOuterBandBufferTicks * TickSize))
                    : Instrument.MasterInstrument.RoundToTickSize(keltnerBig.Lower[0] + (RelayOuterBandBufferTicks * TickSize)))
                : (isLong
                    ? Instrument.MasterInstrument.RoundToTickSize(GetTriggerBandUpper(0) - (1 * TickSize))
                    : Instrument.MasterInstrument.RoundToTickSize(GetTriggerBandLower(0) + (1 * TickSize)));

            if (!EnableRelayMfeProtection)
                return bandSl;

            double barMfeTicks = isLong ? ((High[0] - entryPriceGlobal) / TickSize) : ((entryPriceGlobal - Low[0]) / TickSize);
            if (barMfeTicks > relayMaxFavorableTicks)
                relayMaxFavorableTicks = barMfeTicks;

            double triggerTicks = DollarsToTicks(RelayMfeTriggerDollars);
            double floorOffsetTicks = DollarsToTicks(RelayMfeFloorDollars);
            double floorSl = Instrument.MasterInstrument.RoundToTickSize(
                isLong ? (entryPriceGlobal + (floorOffsetTicks * TickSize)) : (entryPriceGlobal - (floorOffsetTicks * TickSize)));

            if (!relayMfeFloorActive && relayMaxFavorableTicks >= triggerTicks)
            {
                relayMfeFloorActive = true;
                bool improves = isLong ? (floorSl > currentSlPriceGlobal) : (floorSl < currentSlPriceGlobal);
                if (improves)
                    upgradedThisBar = true;

                PrintAndBuffer(string.Format("{0} - [EQUIPO DUMBO v{1} | PROTECCIÓN MFE T{2} ({3})] MFE {4:F1}tk >= {5:F1}tk (${6:F0}) -> Piso SL asegurado en {7:F2} ({8:+0.#;-0.#;0} USD).",
                    Time[0], STRATEGY_VERSION, currentTicketNumber, isLong ? "LONG" : "SHORT", relayMaxFavorableTicks, triggerTicks, GetEffectiveDollars(RelayMfeTriggerDollars), floorSl, GetEffectiveDollars(RelayMfeFloorDollars)));
            }

            return relayMfeFloorActive ? (isLong ? Math.Max(bandSl, floorSl) : Math.Min(bandSl, floorSl)) : bandSl;
        }

        // =================================================================================================
        // CANDADO ESCALONADO POR MFE EN TICKET 1 (v6.0 MEJORA-D1): Blindaje sin recortar TP 48 ticks
        // =================================================================================================
        private double ApplyT1MfeLock(bool isLong, double baseMidlineSl, out bool upgradedThisBar)
        {
            upgradedThisBar = false;
            if (!EnableT1MfeLock)
                return baseMidlineSl;

            // Medir la excursión máxima favorable alcanzada en la barra actual respecto a la entrada
            double barMfeTicks = isLong ? ((High[0] - entryPriceGlobal) / TickSize) : ((entryPriceGlobal - Low[0]) / TickSize);
            if (barMfeTicks > t1MaxFavorableTicks)
                t1MaxFavorableTicks = barMfeTicks;

            int targetStage = 0;
            int triggerTicks = 0;
            int profitTicks = 0;

            if (t1MaxFavorableTicks >= T1MfeLock2TriggerTicks)
            {
                targetStage = 2;
                triggerTicks = T1MfeLock2TriggerTicks;
                profitTicks = T1MfeLock2ProfitTicks;
            }
            else if (t1MaxFavorableTicks >= T1MfeLock1TriggerTicks)
            {
                targetStage = 1;
                triggerTicks = T1MfeLock1TriggerTicks;
                profitTicks = T1MfeLock1ProfitTicks;
            }

            if (targetStage == 0)
                return baseMidlineSl;

            double lockFloorSl = Instrument.MasterInstrument.RoundToTickSize(
                isLong ? (entryPriceGlobal + (profitTicks * TickSize)) : (entryPriceGlobal - (profitTicks * TickSize)));

            if (t1MfeLockStage < targetStage)
            {
                t1MfeLockStage = targetStage;
                bool improvesCurrentSl = isLong ? (lockFloorSl > currentSlPriceGlobal) : (lockFloorSl < currentSlPriceGlobal);
                if (improvesCurrentSl)
                    upgradedThisBar = true;

                PrintAndBuffer(string.Format("{0} - [EQUIPO DUMBO v{1} | CANDADO MFE NIVEL {2} T1 {3}] MFE {4:F1}tk >= {5}tk -> SL protegido en {6:F2} (+{7}tk).",
                    Time[0], STRATEGY_VERSION, targetStage, isLong ? "LONG" : "SHORT", t1MaxFavorableTicks, triggerTicks, lockFloorSl, profitTicks));
            }

            // Respetar el nivel más protector entre la Banda Media y el Candado MFE
            return isLong ? Math.Max(baseMidlineSl, lockFloorSl) : Math.Min(baseMidlineSl, lockFloorSl);
        }
        #endregion

        #region Métodos Auxiliares y Normalización

        // =================================================================================================
        // OBTENER BANDA GATILLO SUPERIOR E INFERIOR (v4.0): Según selector BandaGatillo
        // =================================================================================================
        private double GetTriggerBandUpper(int barsAgo)
        {
            return (BandaGatillo == BandaGatilloEnum.BandaAzul175) ? keltnerSmall.Upper[barsAgo] : keltnerBig.Upper[barsAgo];
        }

        private double GetTriggerBandLower(int barsAgo)
        {
            return (BandaGatillo == BandaGatilloEnum.BandaAzul175) ? keltnerSmall.Lower[barsAgo] : keltnerBig.Lower[barsAgo];
        }

        private string GetTriggerBandName()
        {
            return (BandaGatillo == BandaGatilloEnum.BandaAzul175) ? "Banda Azul 1.75" : "Banda Grande 3.5";
        }

        // =================================================================================================
        // ACTUALIZACIÓN DE CONTADORES: Conteo de EMA 200 en el abismo y velas flotando
        // =================================================================================================
        private void UpdateMarketCounters()
        {
            double emaVal = ema200[0];
            double upperOpposite = (EmaOppositeBandTarget == BandaOpuestaEnum.BandaGrande35) ? keltnerBig.Upper[0] : keltnerSmall.Upper[0];
            double lowerOpposite = (EmaOppositeBandTarget == BandaOpuestaEnum.BandaGrande35) ? keltnerBig.Lower[0] : keltnerSmall.Lower[0];

            if (emaVal < lowerOpposite)
            {
                barsEmaBelowOppositeCount++;
                // ALERTA DE FINA COQUETERÍA: Al alcanzar exactamente 40 barras continuas en abismo alcista
                if (barsEmaBelowOppositeCount == MinBarsEmaOpposite)
                {
                    DispararAlertaEma40(MarketPosition.Long, emaVal);
                }
            }
            else
            {
                barsEmaBelowOppositeCount = 0;
                t1CountInLongAbyss = 0;
            }

            if (emaVal > upperOpposite)
            {
                barsEmaAboveOppositeCount++;
                // ALERTA DE FINA COQUETERÍA: Al alcanzar exactamente 40 barras continuas en abismo bajista
                if (barsEmaAboveOppositeCount == MinBarsEmaOpposite)
                {
                    DispararAlertaEma40(MarketPosition.Short, emaVal);
                }
            }
            else
            {
                barsEmaAboveOppositeCount = 0;
                t1CountInShortAbyss = 0;
            }

            double triggerUpper = GetTriggerBandUpper(0);
            double triggerLower = GetTriggerBandLower(0);

            // v6.0 (BUG-D2): Congelar Puerto y contadores de flotación fuera de ventana operativa RTH, sin detener el conteo macro de EMA200
            int currentTime = ToTime(Time[0]);
            if (FreezeCountersOutsideRth && (currentTime < StartTime || currentTime >= ForceCloseTime))
            {
                floatingBarsLongCount = 0;
                floatingBarsShortCount = 0;
                hasPriceBeenInsideChannel = false;
                return;
            }

            // v5.2: Durante cuarentena activa, congelar contadores de flotación y prohibir activación de puerto
            if (Time[0] < dumboQuarantineEndTime)
            {
                floatingBarsLongCount = 0;
                floatingBarsShortCount = 0;
                hasPriceBeenInsideChannel = false;
                return;
            }

            bool isFloatingLong  = StrictFloatingLowHigh ? (Low[0] > triggerUpper) : (Close[0] > triggerUpper);
            bool isFloatingShort = StrictFloatingLowHigh ? (High[0] < triggerLower) : (Close[0] < triggerLower);

            if (isFloatingLong)
                floatingBarsLongCount++;
            else
                floatingBarsLongCount = 0;

            if (isFloatingShort)
                floatingBarsShortCount++;
            else
                floatingBarsShortCount = 0;

            // v5.2: Monitoreo de presencia en puerto (exige que al menos el MinBarPctInsideChannel % de la barra esté adentro del canal)
            double barRange = High[0] - Low[0];
            double insideTop = Math.Min(High[0], triggerUpper);
            double insideBottom = Math.Max(Low[0], triggerLower);
            double insideRange = Math.Max(0.0, insideTop - insideBottom);
            double pctInside = (barRange > 0) ? (insideRange / barRange) : 1.0;

            if (pctInside >= (MinBarPctInsideChannel / 100.0))
            {
                hasPriceBeenInsideChannel = true;
            }
        }

        // =================================================================================================
        // ALERTA DE FINA COQUETERÍA: Notificación Visual, Sonora y Log al cumplir 40 barras de EMA 200
        // =================================================================================================
        private void DispararAlertaEma40(MarketPosition direction, double emaVal)
        {
            string dirTxt = (direction == MarketPosition.Long) ? "ALCISTA (Abismo Inferior)" : "BAJISTA (Abismo Superior)";

            // 1. Log destacado en Output Window
            Print(string.Format("=============================================================================================================\n" +
                                "{0} - [CAMPANA DUMBO v{1} | ¡EMA 200 ALCANZÓ {2} BARRAS EN EL ABISMO!]\n" +
                                ">>> DIRECCIÓN: {3} | Nivel EMA 200: {4:F2} | Cierre Actual: {5:F2}\n" +
                                ">>> ZONA DE ACECHO MADURA: El abismo macro está 100% activo e independiente de la posición del precio.\n" +
                                "=============================================================================================================",
                Time[0], STRATEGY_VERSION, MinBarsEmaOpposite, dirTxt, emaVal, Close[0]));

            // 2. Alerta Sonora (.wav expuesto en propiedades, por defecto Ding.wav)
            ReproducirAlertaSonora(SoundAlertEma40);

            // 3. Marcador Visual en Gráfica (Flecha y Texto Oro)
            if (EnableEma40Visual)
            {
                if (direction == MarketPosition.Long)
                {
                    Draw.ArrowUp(this, "Ema40_Bull_" + CurrentBar, true, 0, Low[0] - (4 * TickSize), Brushes.Gold);
                    Draw.Text(this, "Ema40_Bull_Txt_" + CurrentBar, "★ EMA 40b", 0, Low[0] - (8 * TickSize), Brushes.Gold);
                }
                else
                {
                    Draw.ArrowDown(this, "Ema40_Bear_" + CurrentBar, true, 0, High[0] + (4 * TickSize), Brushes.Gold);
                    Draw.Text(this, "Ema40_Bear_Txt_" + CurrentBar, "★ EMA 40b", 0, High[0] + (8 * TickSize), Brushes.Gold);
                }
            }
        }

        // =================================================================================================
        // REPRODUCIR ALERTA SONORA: Reproduce archivo .wav de la carpeta sounds de NinjaTrader
        // =================================================================================================
        private void ReproducirAlertaSonora(string soundFile)
        {
            if (!EnableEma40Sound || string.IsNullOrEmpty(soundFile)) return;
            try
            {
                string fullPath = soundFile;
                if (!Path.IsPathRooted(soundFile))
                {
                    fullPath = Path.Combine(NinjaTrader.Core.Globals.InstallDir, "sounds", soundFile);
                }
                if (File.Exists(fullPath))
                {
                    PlaySound(fullPath);
                }
            }
            catch (Exception)
            {
                // Silencioso ante excepciones de audio para no afectar el flujo de cálculo
            }
        }

        // =================================================================================================
        // NORMALIZACIÓN INTELIGENTE DE DÓLARES (MES vs ES)
        // =================================================================================================
        private double GetEffectiveDollars(double inputDollars)
        {
            if (isMicroInstrument)
                return inputDollars >= 100.0 ? (inputDollars / 10.0) : inputDollars;
            return inputDollars < 100.0 ? (inputDollars * 10.0) : inputDollars;
        }
        #endregion

        #region Interfaz WPF: Botón de Pánico y Atajos de Teclado
        private void CreateWPFControls()
        {
            chartWindow = Window.GetWindow(ChartControl.Parent) as Chart;
            if (chartWindow != null && !isSubscribedToKeys)
            {
                chartWindow.KeyDown += OnChartKeyDown;
                isSubscribedToKeys = true;
            }

            panicButton = new System.Windows.Controls.Button
            {
                Content = isStrategyActive ? string.Format("Dumbo ACTIVA (v{0})", STRATEGY_VERSION) : string.Format("Dumbo PAUSADA (v{0})", STRATEGY_VERSION),
                Height = 30,
                Width = 230,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 10, 10, 0),
                FontWeight = FontWeights.Bold,
                FontSize = 11,
                Foreground = Brushes.White,
                Background = isStrategyActive ? Brushes.DarkGreen : Brushes.Crimson,
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(1.5),
                Cursor = Cursors.Hand,
                ToolTip = "Clic o presiona [Ctrl + Espacio] para Alternar / PÁNICO (Liquida posiciones inmediatamente)."
            };

            panicButton.Click += (s, e) => { ToggleStrategyState(); };
            UserControlCollection.Add(panicButton);
        }

        private void OnChartKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Space)
            {
                ToggleStrategyState();
                e.Handled = true;
            }
        }

        private void ToggleStrategyState()
        {
            isStrategyActive = !isStrategyActive;

            if (panicButton != null)
            {
                panicButton.Content = isStrategyActive ? string.Format("Dumbo ACTIVA (v{0})", STRATEGY_VERSION) : string.Format("Dumbo PAUSADA (v{0})", STRATEGY_VERSION);
                panicButton.Background = isStrategyActive ? Brushes.DarkGreen : Brushes.Crimson;
            }

            if (!isStrategyActive)
            {
                if (Position.MarketPosition != MarketPosition.Flat)
                {
                    ExitLong("Boton_Panico_WPF", "");
                    ExitShort("Boton_Panico_WPF", "");
                    Print(string.Format("{0} - [BOTÓN DE PÁNICO DUMBO v{1}] ¡Posiciones liquidadas a mercado!", Time[0], STRATEGY_VERSION));
                }
                waitingForNextRelay = false;
                currentTicketNumber = 0;
                lastCompletedTicket = 0;
                t1MaxFavorableTicks = 0.0;
                t1MfeLockStage = 0;
                t1BlueBandTrailActive = false;
                relayUseOuterBandSl = false;
                relayMaxFavorableTicks = 0.0;
                relayMfeFloorActive = false;
                relayHardCapSlGlobal = 0.0;
            }

            Print(string.Format("{0} - [ESTADO DUMBO v{1}] Estrategia {2}.",
                Time[0], STRATEGY_VERSION, (isStrategyActive ? "ACTIVADA" : "PAUSADA (Pánico)")));
        }

        private void DisposeWPFControls()
        {
            if (chartWindow != null && isSubscribedToKeys)
            {
                chartWindow.KeyDown -= OnChartKeyDown;
                isSubscribedToKeys = false;
            }

            if (panicButton != null)
            {
                UserControlCollection.Remove(panicButton);
                panicButton = null;
            }
        }
        #endregion

        #region Propiedades Expuestas en NinjaTrader UI
        [NinjaScriptProperty]
        [Display(Name = "Versión", GroupName = "01. Información", Order = 1)]
        [ReadOnly(true)]
        public string Version
        {
            get { return string.Format("{0} (MES / ES) - Producción RTH", STRATEGY_VERSION); }
            set { }
        }

        [NinjaScriptProperty]
        [Display(Name = "Pestaña Output NT8", Description = "OutputTab1 = Output 1 (por defecto) | OutputTab2 = Output 2 (separa logs por estrategia).", GroupName = "01. Información", Order = 2)]
        public PrintTo OutputTab { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10)]
        [Display(Name = "Número de Contratos", Description = "Cantidad de contratos a operar (estricto monocontrato = 1)", GroupName = "02. Gestión de Posición", Order = 1)]
        public int Contracts { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Hora Inicio RTH (HHMMSS)", Description = "09:35 AM = 93500", GroupName = "03. Horario Operativo", Order = 1)]
        public int StartTime { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Hora Fin Entradas (HHMMSS)", Description = "03:45 PM = 154500", GroupName = "03. Horario Operativo", Order = 2)]
        public int StopEntriesTime { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Hora Cierre Forzoso (HHMMSS)", Description = "04:00 PM = 160000", GroupName = "03. Horario Operativo", Order = 3)]
        public int ForceCloseTime { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Congelar Puerto Fuera de RTH (Opcional)", Description = "false (v7.0 ganador): mantiene ganadores matutinos RTH. true: no carga puerto ni velas flotantes antes de StartTime.", GroupName = "00. Laboratorio / Switches A-B", Order = 3)]
        public bool FreezeCountersOutsideRth { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Banda Gatillo de Entrada", Description = "Banda de referencia para contar velas flotando y disparar despegue (por defecto: Banda Azul 1.75 - v4.0)", GroupName = "04. Parámetros Gatillo Dumbo (T1)", Order = 0)]
        public BandaGatilloEnum BandaGatillo { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10)]
        [Display(Name = "Velas Flotando Requeridas (T1)", Description = "Mínimo de velas consecutivas despegadas fuera de Banda Gatillo para Ticket 1 (por defecto: 3)", GroupName = "04. Parámetros Gatillo Dumbo (T1)", Order = 1)]
        public int FloatingBarsRequired { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Separación Estricta (Low/High)", Description = "true: Toda la vela flota afuera. false: Solo el Close fuera.", GroupName = "04. Parámetros Gatillo Dumbo (T1)", Order = 2)]
        public bool StrictFloatingLowHigh { get; set; }

        [NinjaScriptProperty]
        [Range(10.0, 100.0)]
        [Display(Name = "% Mínimo Vela Adentro Canal (T1)", Description = "Porcentaje mínimo del rango de la vela que debe estar sumergido adentro de la Banda Gatillo para validar regreso a puerto (por defecto: 50%)", GroupName = "04. Parámetros Gatillo Dumbo (T1)", Order = 3)]
        public double MinBarPctInsideChannel { get; set; }

        [NinjaScriptProperty]
        [Range(0, 50)]
        [Display(Name = "Separación Mínima Banda Gatillo (T1)", Description = "Ticks mínimos por fuera de la Banda Gatillo seleccionada para Ticket 1 (por defecto: 12 ticks)", GroupName = "04. Parámetros Gatillo Dumbo (T1)", Order = 3)]
        public int MinSeparationFromBand35Ticks { get; set; }

        [NinjaScriptProperty]
        [Range(0, 20)]
        [Display(Name = "Cooldown tras Salida (Barras)", Description = "Barras de espera tras SL de Ticket 1 antes de reintentar (por defecto: 3)", GroupName = "04. Parámetros Gatillo Dumbo (T1)", Order = 4)]
        public int CooldownBarsAfterExit { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Exigir Pendiente TEMA 9 Micro", Description = "true: Requiere que la TEMA 9 apunte a favor del trade de forma estricta", GroupName = "04. Parámetros Gatillo Dumbo (T1)", Order = 5)]
        public bool RequireTemaSlope { get; set; }

        [NinjaScriptProperty]
        [Range(2, 50)]
        [Display(Name = "Periodo TEMA 9 Micro", Description = "Periodo de la media rápida TEMA (por defecto: 9)", GroupName = "04. Parámetros Gatillo Dumbo (T1)", Order = 6)]
        public int TemaPeriod { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10)]
        [Display(Name = "Lookback Pendiente TEMA 9", Description = "Barras hacia atrás para medir la pendiente de TEMA 9 (por defecto: 2 barras)", GroupName = "04. Parámetros Gatillo Dumbo (T1)", Order = 7)]
        public int TemaSlopeLookback { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 20.0)]
        [Display(Name = "Techo Velocidad TEMA 9 en T1 (Opcional)", Description = "0 (v7.0 ganador): apagado. >0: velocidad máxima (pts/barra) permitida en TEMA 9 al disparar T1.", GroupName = "00. Laboratorio / Switches A-B", Order = 6)]
        public double T1MaxTemaSlope { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Exigir Color Vela Gatillo en T1 (Opcional)", Description = "false (v7.0 ganador): no retrasa entradas T1. true: la barra gatillo de T1 debe cerrar a favor.", GroupName = "00. Laboratorio / Switches A-B", Order = 7)]
        public bool RequireT1TriggerCandleColor { get; set; }

        [NinjaScriptProperty]
        [Range(10, 500)]
        [Display(Name = "Barras Mínimas EMA en Abismo", Description = "Barras continuas que la EMA 200 debe llevar fuera de banda opuesta (por defecto: 40)", GroupName = "05. Filtro Macro EMA 200", Order = 1)]
        public int MinBarsEmaOpposite { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Banda Opuesta de Referencia", Description = "Banda contra la cual se mide si la EMA 200 está en el abismo", GroupName = "05. Filtro Macro EMA 200", Order = 2)]
        public BandaOpuestaEnum EmaOppositeBandTarget { get; set; }

        [NinjaScriptProperty]
        [Range(1, 20)]
        [Display(Name = "Lookback Pendiente EMA 200", Description = "Barras hacia atrás para calcular si la pendiente de EMA 200 está a favor", GroupName = "05. Filtro Macro EMA 200", Order = 3)]
        public int EmaSlopeLookback { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Exigir Pendiente EMA a Favor", Description = "true: Requiere que la EMA 200 apunte a favor del trade", GroupName = "05. Filtro Macro EMA 200", Order = 4)]
        public bool RequireEmaSlope { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 100.0)]
        [Display(Name = "Distancia Mínima EMA 200 a Banda 3.5 (Ticks)", Description = "Separación mínima en ticks entre la EMA 200 y la banda externa del Canal Grande (3.5 ATR) al momento de disparar Ticket 1 (por defecto: 10 ticks)", GroupName = "05. Filtro Macro EMA 200", Order = 5)]
        public double MinEmaDistanceFromBigBandTicks { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Sonido Alerta EMA 40b", Description = "Archivo de audio .wav ubicado en la carpeta sounds de NinjaTrader 8 (por defecto Ding.wav)", GroupName = "05. Filtro Macro EMA 200", Order = 6)]
        public string SoundAlertEma40 { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Activar Sonido Alerta EMA 40b", Description = "true: Emite alerta sonora al momento en que EMA 200 alcanza 40 barras continuas en abismo", GroupName = "05. Filtro Macro EMA 200", Order = 7)]
        public bool EnableEma40Sound { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Activar Flecha Visual EMA 40b", Description = "true: Dibuja flecha y texto en la gráfica cuando EMA 200 alcanza 40 barras continuas en abismo", GroupName = "05. Filtro Macro EMA 200", Order = 8)]
        public bool EnableEma40Visual { get; set; }

        [NinjaScriptProperty]
        [Range(5.0, 5000.0)]
        [Display(Name = "TP Limit Ticket 1 ($)", Description = "Meta de ganancia fija para Ticket 1 ($60 MES nativo / auto-escala a $600 ES)", GroupName = "06. Campaña Relevos: Metas Take Profit ($)", Order = 1)]
        public double Ticket1TpDollars { get; set; }

        [NinjaScriptProperty]
        [Range(5.0, 5000.0)]
        [Display(Name = "TP Limit Tickets 2 y 3 ($)", Description = "Meta de ganancia fija para Tickets 2 y 3 ($30 MES nativo / auto-escala a $300 ES)", GroupName = "06. Campaña Relevos: Metas Take Profit ($)", Order = 2)]
        public double Ticket23TpDollars { get; set; }

        [NinjaScriptProperty]
        [Range(5.0, 5000.0)]
        [Display(Name = "TP Limit Tickets 4+ ($)", Description = "Meta de ganancia fija para Tickets 4 en adelante ($20 MES nativo / auto-escala a $200 ES)", GroupName = "06. Campaña Relevos: Metas Take Profit ($)", Order = 3)]
        public double Ticket4PlusTpDollars { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10)]
        [Display(Name = "Barras Descanso Relevos T2/T3", Description = "Barras de respiro táctico tras cobrar TP antes de evaluar T2 y T3 (por defecto: 3 barras - v5.2)", GroupName = "07. Campaña Relevos: Distancias Exteriores", Order = 0)]
        public int RelayCooldownBars { get; set; }

        [NinjaScriptProperty]
        [Range(1, 15)]
        [Display(Name = "Barras Descanso Relevos T4+ (Opcional)", Description = "Barras de enfriamiento ampliado si MaxRelayTicket > 3 y entra a T4+ (5 por defecto).", GroupName = "00. Laboratorio / Switches A-B", Order = 2)]
        public int RelayLateCooldownBars { get; set; }

        [NinjaScriptProperty]
        [Range(1, 99)]
        [Display(Name = "Ticket Máximo de Campaña", Description = "3 (v7.0 ganador): cierra la ola tras cobrar T3. 99 = relevos ilimitados.", GroupName = "00. Laboratorio / Switches A-B", Order = 1)]
        public int MaxRelayTicket { get; set; }

        [NinjaScriptProperty]
        [Range(10, 100)]
        [Display(Name = "Distancia Mínima Relevos T2/T3 (Ticks)", Description = "Separación mínima fuera de Banda 3.5 requerida para disparar Tickets 2 y 3 (por defecto: 30 ticks)", GroupName = "07. Campaña Relevos: Distancias Exteriores", Order = 3)]
        public int RelayMinDistanceTicks { get; set; }

        [NinjaScriptProperty]
        [Range(10, 100)]
        [Display(Name = "Distancia Mínima Relevos T4+ (Ticks)", Description = "Separación mínima fuera de Banda 3.5 requerida para disparar Tickets 4+ (por defecto: 35 ticks - El Peaje Caro)", GroupName = "07. Campaña Relevos: Distancias Exteriores", Order = 4)]
        public int RelayLateMinDistanceTicks { get; set; }

        [NinjaScriptProperty]
        [Range(20, 60)]
        [Display(Name = "Umbral Distancia Stage 1 (Ticks)", Description = "Distancia exterior a partir de la cual se adelanta el SL a Stage 1 (por defecto: 35 ticks)", GroupName = "08. Opción B: Salto Escalonado de Stop Loss", Order = 1)]
        public int StagedStage1DistanceTicks { get; set; }

        [NinjaScriptProperty]
        [Range(1, 30)]
        [Display(Name = "Avance SL en Stage 1 (Ticks)", Description = "Ticks por delante de Banda 3.5 para anclar el SL en Stage 1 (por defecto: 12 ticks)", GroupName = "08. Opción B: Salto Escalonado de Stop Loss", Order = 2)]
        public int StagedStage1SlAdvanceTicks { get; set; }

        [NinjaScriptProperty]
        [Range(25, 80)]
        [Display(Name = "Umbral Distancia Stage 2 (Ticks)", Description = "Distancia exterior a partir de la cual se adelanta el SL a Stage 2 (por defecto: 40 ticks)", GroupName = "08. Opción B: Salto Escalonado de Stop Loss", Order = 3)]
        public int StagedStage2DistanceTicks { get; set; }

        [NinjaScriptProperty]
        [Range(1, 40)]
        [Display(Name = "Avance SL en Stage 2 (Ticks)", Description = "Ticks por delante de Banda 3.5 para anclar el SL en Stage 2 (por defecto: 20 ticks)", GroupName = "08. Opción B: Salto Escalonado de Stop Loss", Order = 4)]
        public int StagedStage2SlAdvanceTicks { get; set; }

        [NinjaScriptProperty]
        [Range(1, 40)]
        [Display(Name = "Avance SL en Ticket 4+ (Ticks)", Description = "Ticks por delante de Banda 3.5 para ceñir el SL en Tickets 4 en adelante y blindar ganancias (por defecto: 12 ticks)", GroupName = "08. Opción B: Salto Escalonado de Stop Loss", Order = 5)]
        public int Ticket4PlusSlAdvanceTicks { get; set; }

        [NinjaScriptProperty]
        [Range(2.0, 100.0)]
        [Display(Name = "T4+ Trailing SL Escudo ($ USD)", Description = "Distancia de Trailing Stop para Relevos T4+ ($20 USD nativo MES = 16 ticks / auto-escala a $200 ES - v5.2). Persigue al precio a favor a esta distancia.", GroupName = "08. Opción B: Salto Escalonado de Stop Loss", Order = 6)]
        public double Ticket4PlusTrailingSlDollars { get; set; }

        [NinjaScriptProperty]
        [Range(0, 120)]
        [Display(Name = "Tope SL Máximo Relevos T2/T3 (Ticks)", Description = "0 (v7.0 ganador): sin tope intrabar. >0: StopMarket máximo en ticks para T2/T3.", GroupName = "00. Laboratorio / Switches A-B", Order = 5)]
        public int RelayMaxSlTicks { get; set; }

        [NinjaScriptProperty]
        [Range(0, 10)]
        [Display(Name = "Colchón Respiro SL Banda Media T1 (Ticks)", Description = "Margen de holgura detrás de la Banda Media en Ticket 1 (por defecto: 3 ticks - v4.0 / v5.4)", GroupName = "08. Opción B: Salto Escalonado de Stop Loss", Order = 8)]
        public int SlBufferTicks { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Activar Candado MFE en T1 (Opcional)", Description = "false (v7.0 ganador): deja respirar T1 hasta Midline. true: activa pisos MFE antes del TP de 48tk.", GroupName = "00. Laboratorio / Switches A-B", Order = 4)]
        public bool EnableT1MfeLock { get; set; }

        [NinjaScriptProperty]
        [Range(10, 60)]
        [Display(Name = "Candado MFE Nivel 1 - Gatillo (Ticks)", Description = "v6.0: Ticks de MFE necesarios en T1 para activar el primer piso protector (38tk = $47.50 MES).", GroupName = "08. Opción B: Salto Escalonado de Stop Loss", Order = 10)]
        public int T1MfeLock1TriggerTicks { get; set; }

        [NinjaScriptProperty]
        [Range(0, 40)]
        [Display(Name = "Candado MFE Nivel 1 - Piso SL (+Ticks)", Description = "v6.0: Ticks positivos asegurados en Nivel 1 (4tk = BE + colchón comisión).", GroupName = "08. Opción B: Salto Escalonado de Stop Loss", Order = 11)]
        public int T1MfeLock1ProfitTicks { get; set; }

        [NinjaScriptProperty]
        [Range(15, 60)]
        [Display(Name = "Candado MFE Nivel 2 - Gatillo (Ticks)", Description = "v6.0: Ticks de MFE necesarios en T1 para activar el segundo piso protector (42tk = $52.50 MES).", GroupName = "08. Opción B: Salto Escalonado de Stop Loss", Order = 12)]
        public int T1MfeLock2TriggerTicks { get; set; }

        [NinjaScriptProperty]
        [Range(1, 45)]
        [Display(Name = "Candado MFE Nivel 2 - Piso SL (+Ticks)", Description = "v6.0: Ticks positivos asegurados en Nivel 2 (20tk = +$23.70 USD netos MES).", GroupName = "08. Opción B: Salto Escalonado de Stop Loss", Order = 13)]
        public int T1MfeLock2ProfitTicks { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "8. Activar Salto SL T1 a Banda Azul (MFE $)", Description = "Mejora 1A: false (paridad v7.0). true: al tocar el MFE en $ USD configurado, muda el trailing SL de T1 desde la Línea Blanca a Banda Azul 1.75.", GroupName = "00. Laboratorio / Switches A-B", Order = 8)]
        public bool EnableT1BlueBandMfeTrail { get; set; }

        [NinjaScriptProperty]
        [Range(5.0, 60.0)]
        [Display(Name = "9. T1 MFE Salto a Banda Azul ($ USD)", Description = "Mejora 1A: MFE en dólares MES para pasar SL de T1 a Banda Azul 1.75 (ej. $30 o $35 USD; auto-escala en ES/contratos).", GroupName = "00. Laboratorio / Switches A-B", Order = 9)]
        public double T1BlueBandMfeTriggerDollars { get; set; }

        [NinjaScriptProperty]
        [Range(0, 10)]
        [Display(Name = "10. T1 Respiro detrás Banda Azul (Ticks)", Description = "Mejora 1A: Colchón en ticks detrás de Banda Azul 1.75 cuando salta el SL de T1 (1 tick por defecto).", GroupName = "00. Laboratorio / Switches A-B", Order = 10)]
        public int T1BlueBandBufferTicks { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "11. T2/T3 SL Inicial en Banda 3.5 (si Afuera)", Description = "Mejora 1B: false (paridad v7.0). true: si T2/T3 entra afuera de Banda Grande 3.5, ancla su SL ahí en vez de Banda Azul 1.75.", GroupName = "00. Laboratorio / Switches A-B", Order = 11)]
        public bool EnableRelayOuterBandSl { get; set; }

        [NinjaScriptProperty]
        [Range(0, 10)]
        [Display(Name = "12. T2/T3 Respiro detrás Banda 3.5 (Ticks)", Description = "Mejora 1B: Colchón en ticks detrás de Banda Grande 3.5 para T2/T3 (1 tick por defecto).", GroupName = "00. Laboratorio / Switches A-B", Order = 12)]
        public int RelayOuterBandBufferTicks { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "13. Activar Protección MFE en T2/T3 ($)", Description = "Mejora 1B: false (paridad v7.0). true: al llegar al MFE en $ USD (ej. $15 = mitad de $30), protege un piso en dólares.", GroupName = "00. Laboratorio / Switches A-B", Order = 13)]
        public bool EnableRelayMfeProtection { get; set; }

        [NinjaScriptProperty]
        [Range(2.0, 40.0)]
        [Display(Name = "14. T2/T3 MFE Protección ($ USD)", Description = "Mejora 1B: MFE en dólares MES requerido en T2/T3 para activar piso SL ($15 USD por defecto).", GroupName = "00. Laboratorio / Switches A-B", Order = 14)]
        public double RelayMfeTriggerDollars { get; set; }

        [NinjaScriptProperty]
        [Range(-30.0, 25.0)]
        [Display(Name = "15. T2/T3 Piso SL tras MFE ($ USD)", Description = "Mejora 1B: Piso SL en dólares tras tocar el MFE en T2/T3 (0 = Break-Even exacto; -5 = máx pérdida -$5; +2 = BE con colchón).", GroupName = "00. Laboratorio / Switches A-B", Order = 15)]
        public double RelayMfeFloorDollars { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "16. Activar TP Reducido en T1 Secundario", Description = "Mejora 2: false (paridad v7.0). true: solo el 1er T1 del envión EMA 200 busca $60; del 2do T1 en adelante busca TP reducido mientras EMA 200 siga afuera.", GroupName = "00. Laboratorio / Switches A-B", Order = 16)]
        public bool EnableSecondaryT1ReducedTp { get; set; }

        [NinjaScriptProperty]
        [Range(10.0, 60.0)]
        [Display(Name = "17. TP T1 Secundario ($ USD)", Description = "Mejora 2: Meta de TP en dólares MES para el 2do+ T1 del mismo envión (ej. $30 o $40 USD).", GroupName = "00. Laboratorio / Switches A-B", Order = 17)]
        public double SecondaryT1TpDollars { get; set; }

        [NinjaScriptProperty]
        [Range(0, 60)]
        [Display(Name = "Minutos Cuarentena de Saciedad", Description = "Minutos de congelamiento tras finalizar campaña o SL secundario (por defecto: 0 min - v5.4)", GroupName = "09. Gestión de Seguridad y Cuarentena", Order = 1)]
        public int QuarantineMinutes { get; set; }

        [NinjaScriptProperty]
        [Range(10, 200)]
        [Display(Name = "Stop Catastrófico Máximo (Ticks)", Description = "Riesgo máximo absoluto de seguridad por contrato (por defecto: 80 ticks = 20 pts = $100 MES)", GroupName = "09. Gestión de Seguridad y Cuarentena", Order = 2)]
        public int MaxCatastrophicStopTicks { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 5.0)]
        [Display(Name = "Multiplicador Keltner Grande", GroupName = "10. Canales e Indicadores Técnicos", Order = 1)]
        public double KeltnerBigMult { get; set; }

        [NinjaScriptProperty]
        [Range(0.5, 3.0)]
        [Display(Name = "Multiplicador Keltner Pequeño", GroupName = "10. Canales e Indicadores Técnicos", Order = 2)]
        public double KeltnerSmallMult { get; set; }

        [NinjaScriptProperty]
        [Range(10, 100)]
        [Display(Name = "Periodo Keltner", GroupName = "10. Canales e Indicadores Técnicos", Order = 3)]
        public int KeltnerPeriod { get; set; }

        [NinjaScriptProperty]
        [Range(20, 300)]
        [Display(Name = "Periodo EMA Gravedad", GroupName = "10. Canales e Indicadores Técnicos", Order = 4)]
        public int EmaPeriod { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Exportar a Journal Web", Description = "Checkbox maestro de solo lectura: true = envía trades y días $0.00 al Journal Web automáticamente (por defecto FALSE para no contaminar pruebas experimentales).", GroupName = "11. Integración Journal Web", Order = 1)]
        public bool EnableJournalExport { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "URL Ingest HTTP", Description = "Endpoint HTTP de TradingJournalWeb (por defecto http://localhost:3000/api/ingest).", GroupName = "11. Integración Journal Web", Order = 2)]
        public string JournalEndpointUrl { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Carpeta Respaldo Inbox", Description = "Carpeta local donde se guardan JSON si el servidor Web está apagado.", GroupName = "11. Integración Journal Web", Order = 3)]
        public string JournalInboxPath { get; set; }
        #endregion

        #region Integración Solo Lectura con Journal Web (Opción B + C)
        /// <summary>
        /// Imprime en el Output de NT8 y alimenta el buffer de log del exportador sin afectar el cálculo en barra.
        /// </summary>
        private void PrintAndBuffer(string message)
        {
            Print(message);
            if (journalExporter != null)
            {
                journalExporter.AppendLogLine(message);
            }
        }

        /// <summary>
        /// Captura los parámetros activos de la sesión para documentar con qué calibración corrió la estrategia.
        /// </summary>
        private Dictionary<string, object> BuildJournalSessionParameters()
        {
            return new Dictionary<string, object>
            {
                { "Contracts", Contracts },
                { "StartTime", StartTime },
                { "StopEntriesTime", StopEntriesTime },
                { "ForceCloseTime", ForceCloseTime },
                { "FreezeCountersOutsideRth", FreezeCountersOutsideRth },
                { "BandaGatillo", BandaGatillo.ToString() },
                { "FloatingBarsRequired", FloatingBarsRequired },
                { "MinBarPctInsideChannel", MinBarPctInsideChannel },
                { "MinSeparationFromBand35Ticks", MinSeparationFromBand35Ticks },
                { "MinBarsEmaOpposite", MinBarsEmaOpposite },
                { "MinEmaDistanceFromBigBandTicks", MinEmaDistanceFromBigBandTicks },
                { "RequireEmaSlope", RequireEmaSlope },
                { "RequireTemaSlope", RequireTemaSlope },
                { "T1MaxTemaSlope", T1MaxTemaSlope },
                { "RequireT1TriggerCandleColor", RequireT1TriggerCandleColor },
                { "SlBufferTicks", SlBufferTicks },
                { "EnableT1MfeLock", EnableT1MfeLock },
                { "EnableT1BlueBandMfeTrail", EnableT1BlueBandMfeTrail },
                { "T1BlueBandMfeTriggerDollars", T1BlueBandMfeTriggerDollars },
                { "T1BlueBandBufferTicks", T1BlueBandBufferTicks },
                { "EnableRelayOuterBandSl", EnableRelayOuterBandSl },
                { "RelayOuterBandBufferTicks", RelayOuterBandBufferTicks },
                { "EnableRelayMfeProtection", EnableRelayMfeProtection },
                { "RelayMfeTriggerDollars", RelayMfeTriggerDollars },
                { "RelayMfeFloorDollars", RelayMfeFloorDollars },
                { "EnableSecondaryT1ReducedTp", EnableSecondaryT1ReducedTp },
                { "SecondaryT1TpDollars", SecondaryT1TpDollars },
                { "T1MfeLock1TriggerTicks", T1MfeLock1TriggerTicks },
                { "T1MfeLock1ProfitTicks", T1MfeLock1ProfitTicks },
                { "T1MfeLock2TriggerTicks", T1MfeLock2TriggerTicks },
                { "T1MfeLock2ProfitTicks", T1MfeLock2ProfitTicks },
                { "RelayCooldownBars", RelayCooldownBars },
                { "RelayLateCooldownBars", RelayLateCooldownBars },
                { "MaxRelayTicket", MaxRelayTicket },
                { "RelayMaxSlTicks", RelayMaxSlTicks },
                { "RelayMinDistanceTicks", RelayMinDistanceTicks },
                { "RelayLateMinDistanceTicks", RelayLateMinDistanceTicks },
                { "QuarantineMinutes", QuarantineMinutes },
                { "MaxCatastrophicStopTicks", MaxCatastrophicStopTicks }
            };
        }

        /// <summary>
        /// Guarda la fotografía técnica de contexto al instante del disparo y calcula únicamente auto-tags objetivos.
        /// </summary>
        private void CaptureDumboEntrySnapshot(
            int ticketNumber,
            MarketPosition dir,
            double separationTicks,
            double emaDistFromBigBandTicks,
            double emaSlope,
            double temaSlope,
            double slRiskTicks,
            int barsInAbyss)
        {
            if (journalExporter == null || !journalExporter.Enabled)
                return;

            double midlineSlope = (CurrentBar >= 3) ? (keltnerBig.Midline[0] - keltnerBig.Midline[3]) / 3.0 : 0.0;
            bool isLong = (dir == MarketPosition.Long);
            bool recentEma10tk = (ticketNumber == 1 && (CurrentBar - lastEma10tkBlockedBar) <= 15);

            activeCampaignTelemetry = new Dictionary<string, object>
            {
                { "ticketNumber", ticketNumber },
                { "triggerBand", GetTriggerBandName() },
                { "separationTicks", Math.Round(separationTicks, 2) },
                { "emaDistanceFromBigBandTicks", Math.Round(emaDistFromBigBandTicks, 2) },
                { "barsInAbyss", barsInAbyss },
                { "emaSlope", Math.Round(emaSlope, 4) },
                { "temaSlope", Math.Round(temaSlope, 4) },
                { "midlineSlope3b", Math.Round(midlineSlope, 4) },
                { "slRiskTicks", Math.Round(slRiskTicks, 1) },
                { "cameAfterEma10tkBlock", recentEma10tk },
                { "lastEmaBlockDistTicks", recentEma10tk ? Math.Round(lastEma10tkBlockedDist, 1) : 0.0 }
            };

            // Solo auto-tags objetivos de contexto (sin duplicar salidas ni etiquetas humanas post-trade)
            List<string> tags = new List<string>();
            if (recentEma10tk)
                tags.Add("#ema-10tk-tardio");
            if (ticketNumber == 1 && separationTicks >= MinSeparationFromBand35Ticks && separationTicks < MinSeparationFromBand35Ticks + 2.0)
                tags.Add("#sep-12tk");
            if (ticketNumber == 1 && barsInAbyss >= 80)
                tags.Add("#extendido-40b");
            if (ticketNumber >= 2 && slRiskTicks >= 28.0)
                tags.Add("#relevo-sl-ancho");
            if ((isLong && midlineSlope < 0) || (!isLong && midlineSlope > 0))
                tags.Add("#midline-en-contra");

            activeCampaignAutoTags = tags;
            activeCampaignContextNote = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "[Auto NT8 · Dumbo v{0}] Ticket {1} {2} | Gatillo: {3} (+{4:F1}tk) | SL inicial: {5:F1}tk | Midline pend: {6:+0.000;-0.000;0.000}{7}.",
                STRATEGY_VERSION,
                ticketNumber,
                isLong ? "LONG" : "SHORT",
                GetTriggerBandName(),
                separationTicks,
                slRiskTicks,
                midlineSlope,
                ticketNumber == 1
                    ? string.Format(System.Globalization.CultureInfo.InvariantCulture, " | EMA-B3.5: {0:F1}tk ({1}b)", emaDistFromBigBandTicks, barsInAbyss)
                    : string.Empty);
        }

        /// <summary>
        /// Toma las patas cerradas oficiales desde SystemPerformance.AllTrades y despacha la campaña al Journal Web.
        /// </summary>
        private void ExportPendingDumboTradesForJournal(int ticketHint = 0)
        {
            if (journalExporter == null || !journalExporter.Enabled || State != State.Realtime)
                return;
            if (SystemPerformance == null || SystemPerformance.AllTrades == null)
                return;
            if (SystemPerformance.AllTrades.Count <= lastJournalExportedTradeCount)
                return;

            for (int i = lastJournalExportedTradeCount; i < SystemPerformance.AllTrades.Count; i++)
            {
                Trade t = SystemPerformance.AllTrades[i];
                if (t == null || t.Entry == null || t.Exit == null)
                    continue;

                string dirStr = (t.Entry.MarketPosition == MarketPosition.Short) ? "SHORT" : "LONG";
                int bars = Math.Max(1, (t.Exit.BarIndex - t.Entry.BarIndex) + 1);

                JournalLegRecord leg = new JournalLegRecord
                {
                    EntryName  = string.IsNullOrWhiteSpace(t.Entry.Name) ? ("Dumbo_" + dirStr) : t.Entry.Name,
                    ExitName   = string.IsNullOrWhiteSpace(t.Exit.Name) ? "Exit_Dumbo" : t.Exit.Name,
                    Qty        = Math.Max(1, t.Quantity),
                    EntryPrice = t.Entry.Price,
                    ExitPrice  = t.Exit.Price,
                    EntryTime  = t.Entry.Time,
                    ExitTime   = t.Exit.Time,
                    NetPnl     = t.ProfitCurrency,
                    Commission = t.Commission + t.Fee,
                    Bars       = bars,
                    Mae        = t.MaeCurrency,
                    Mfe        = t.MfeCurrency
                };

                string fullRawLog = journalExporter.ConsumeCampaignLog();
                string autoNote = string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "{0}\nResultado: {1} ({2:+$0.00;-$0.00;$0.00} USD netos) | Com: ${3:F2} | MAE: ${4:F2} / MFE: ${5:F2} | {6} barras.",
                    string.IsNullOrEmpty(activeCampaignContextNote)
                        ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "[Auto NT8 · Dumbo v{0}] {1} {2}", STRATEGY_VERSION, leg.EntryName, dirStr)
                        : activeCampaignContextNote,
                    leg.ExitName,
                    leg.NetPnl,
                    leg.Commission,
                    leg.Mae,
                    leg.Mfe,
                    leg.Bars);

                JournalCampaignData camp = new JournalCampaignData
                {
                    SetupName   = "Dumbo",
                    Direction   = dirStr,
                    Legs        = new List<JournalLegRecord> { leg },
                    Telemetry   = activeCampaignTelemetry,
                    RawLog      = fullRawLog,
                    Tags        = activeCampaignAutoTags != null ? new List<string>(activeCampaignAutoTags) : new List<string>(),
                    TraderNotes = autoNote
                };

                journalExporter.ExportCampaignAsync(camp, true);
                activeCampaignTelemetry   = null;
                activeCampaignAutoTags    = new List<string>();
                activeCampaignContextNote = string.Empty;
            }

            lastJournalExportedTradeCount = SystemPerformance.AllTrades.Count;
        }
        #endregion
    }
}
