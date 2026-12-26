#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.SuperDom;
using NinjaTrader.Gui.Tools;
using NinjaTrader.Data;
using NinjaTrader.NinjaScript;
using NinjaTrader.Core.FloatingPoint;
using NinjaTrader.NinjaScript.Indicators;
using NinjaTrader.NinjaScript.DrawingTools;
#endregion

// =========================================================================================================
// ESTRATEGIA: Tick610_CascadaVegaES - "Cascada Vega ES/MES"
// Desarrollado con Mentoría Cuantitativa Institucional para Gráficas de 610 Ticks en Futuros ES / MES.
// VERSIÓN: 10.2 - Cascada Vega ES/MES [v10.1 Oficial Congelada + Laboratorio As 5: Extremo a Extremo (PROPUESTA-C7) 1 Contrato]
//
// LOS ASES ACTIVOS:
//   1. As 4: [Cascada]   - El Tren Bala Institucional con Entrada Rápida Pura
//                          - Escalón Progresivo (Opción A): Arranque en |m| >= 0.1500 (Barra 1) y Confirmación de Gatillo > 0.1600 (Barra >= 2).
//                          - Techo Máximo Exterior: Prohibido entrar a más de 30 ticks fuera de Banda 3.5 (Anti-Agotamiento).
//                          - Filtro Micro: Pendiente TEMA 9 en 5 barras a favor del trade.
//                          - Filtro Macro: EMA 200 por debajo de Línea Media (Long) o por arriba de Línea Media (Short).
//                          - Gestión Estructural v1.0:
//                            * TRADE 1: Take Profit Fijo de Franco-Tirador a +$470 USD (sin retrocesos ni trailing).
//                              Al tocar el target: ¡ZAS! Llena en el precio exacto, asegura la ganancia y apaga el bot ⛷️.
//                            * TRADES 2+: Clímax Ratchet Asfixiante (+ $300 USD con respiro de 6 ticks) para proteger el capital.
//                            * Stop Inicial en Línea Media si entra dentro del canal.
//                            * Trailing Stop en Banda Pequeña 1.75 por Cierre Estricto de Vela (Close[0]).
//                          - Reintento Quirúrgico (Segundo Boleto): 1 único reintento tras salir vivo por mecha sin ganar $180.
//                          - Cuarentena de Saciedad: 10 minutos de congelamiento tras ganar >= $180 USD netos.
//   2. As 3: [Ratchet]   - Súper-tendencia vertical institucional real (Sniper latente).
//
// GESTIÓN DE RIESGO INTELIGENTE Y HORARIO INSTITUCIONAL:
//   - Horario de Inicio Cascada: 09:50 AM EST (CascadaStartTime = 95000) sincronizado con RTH.
//   - Corte de Operativa a las 12:00 PM EST (Tier1CutoffTime = 120000): Protege el capital eliminando el mediodía picado.
//   - Cortacircuito Inicial: -$650 USD (ES) / -$65 USD (MES).
//   - Escalón 1 (+$400): Piso protegido en +$250 USD.
//   - Escalón 2 (+$600): Piso protegido en +$500 USD.
//   - Modo Dulce (+$900+): Trailing Infinito (Piso = Récord Ganado - Colchón $150).
//   - Botón de Pánico WPF en Gráfica y Atajo de Teclado (Ctrl + Espacio).
// =========================================================================================================

namespace NinjaTrader.NinjaScript.Strategies
{
    public class Tick610_CascadaVegaES : Strategy
    {
        #region Variables y Enumeraciones

        // === CONSTANTES GLOBALES DE VERSIÓN Y ARQUITECTURA ===
        public const string STRATEGY_VERSION = "10.2";
        public const string LAB_GROUP_NAME   = "00. Laboratorio / Switches A-B";
        public const string RATCHET_GROUP_NAME = "06. As 3: Ratchet v10.1";
        public const string EXTREMO_GROUP_NAME = "06b. As 5: Extremo a Extremo (3.5 -> 3.5)";

        // Etiqueta limpia en el panel de la gráfica (oculta la fila gigante de parámetros y URLs de NT8)
        public override string DisplayName
        {
            get { return (State == State.SetDefaults || ChartControl == null) ? Name : string.Format("CascadaVega v{0}", STRATEGY_VERSION); }
        }

        // === ENUMERACIÓN DE CONFIRMACIÓN DE VELAS EN RATCHET (v10.0) ===
        public enum RatchetCandleConfirmModeEnum
        {
            [Description("0. Off (Sin filtro de velas)")]
            Off_BaseV90,

            [Description("1. Últimas 2 velas cerradas a favor (V3 + V4)")]
            Last2Candles_V3V4,

            [Description("2. Últimas 3 velas cerradas a favor (V2 + V3 + V4)")]
            Last3Candles_V2V3V4,

            [Description("3. Todas las 4 velas desde Swing a favor (V1..V4)")]
            All4Candles_V1toV4,

            [Description("4. Esperar a Barra 5 (Pre-arma Swing 4 + exige V4 y V5)")]
            WaitBar5_V4V5
        }

        // === ENUMERACIÓN DE MODO OPERATIVO DE CASCADA v7.0 ===
        public enum CascadaModoEnum
        {
            SoloApertura,
            TodoElDia
        }

        // === ENUMERACIONES DE AS 5: EXTREMO A EXTREMO (v10.2 - PROPUESTA-C7) ===
        public enum ExtremoEmaFilterModeEnum
        {
            [Description("0. Contra EMA 200 y EMA fuera 1.75 (Oficial 12/18)")]
            ContraEma200_Afuera175 = 0,
            [Description("1. Contra EMA 200 y EMA fuera 3.5 (Extremo)")]
            ContraEma200_Afuera35 = 1,
            [Description("2. Solo contra EMA 200 (Sin distancia mínima)")]
            SoloContraEma200 = 2,
            [Description("3. Cualquier EMA 200 (Sin restricción macro)")]
            CualquierEma = 3
        }

        public enum ExtremoTargetModeEnum
        {
            [Description("0. Banda 3.5 Opuesta (Extremo a Extremo puro)")]
            Banda35Opuesta = 0,
            [Description("1. Banda 1.75 Opuesta (Conservador)")]
            Banda175Opuesta = 1,
            [Description("2. Banda 3.5 + Choke 4tk (Corredor)")]
            Banda35_Choke4tk = 2
        }

        // === ENUMERACIÓN DE LOS ASES ===
        private enum AceType
        {
            None,
            As1_Zona1_100Bar,
            As2_SOBB,
            As3_Ratchet,
            As4_Cascada50,
            As5_ExtremoExtremo
        }
        private AceType currentAce = AceType.None;

        // === VARIABLES DEL AS 1: ZONA 1 (100 BARRAS - GOLAZO A LÍNEA MEDIA EN 40 BARRAS) ===
        private int lastTemaSide = 0;              // 1 = Arriba de EMA200, -1 = Debajo de EMA200
        private bool crossUpConsumed = false;
        private bool crossDownConsumed = false;
        private int barsBelowEmaWithoutCross = 0;  // Acumulación continua con TEMA/Precio bajo EMA200
        private int barsAboveEmaWithoutCross = 0;  // Acumulación continua con TEMA/Precio sobre EMA200
        private bool z1LongArmed = false;          // Acumulación de 100 barras completada para Largo
        private bool z1ShortArmed = false;         // Acumulación de 100 barras completada para Corto
        private bool z1WaitingForMidlineLong = false; // Cronómetro activo tras cruce TEMA buscando toque de Línea Media (máx 40 barras)
        private int z1MidlineCountdownLong = 0;      // Contador de barras transcurridas tras el cruce para Largo
        private bool z1WaitingForMidlineShort = false;// Cronómetro activo tras cruce TEMA buscando toque de Línea Media (máx 40 barras)
        private int z1MidlineCountdownShort = 0;     // Contador de barras transcurridas tras el cruce para Corto
        private bool z1C1Achieved = false;           // Contrato 1 cerrado a +8 ticks (BE armado)
        private bool z1C2Achieved = false;           // Contrato 2 cerrado a +16 ticks
        private bool z1ChokeActive = false;          // Contrato 3 Runner en Modo Ahogo (8 ticks)

        // === VARIABLES DEL AS 2: SOBB (SurferOutBigBanda - GATILLO 2 CAPAS + ESTRUCTURA CONSECUTIVA v9.0) ===
        private bool sobbArmedLong = false;        // Fase 1: TEMA 9 cruzó Upper 3.5 (Espera activa a que la vela salga)
        private bool sobbArmedShort = false;       // Fase 1: TEMA 9 cruzó Lower 3.5 (Espera activa a que la vela salga)
        private bool sobbHasFloatedLong = false;   // Bandera de vela flotando afuera para Largos
        private bool sobbHasFloatedShort = false;  // Bandera de vela flotando afuera para Cortos
        private int  sobbFloatingBarsCountLong = 0;  // Contador de barras consecutivas flotando afuera en Largos
        private int  sobbFloatingBarsCountShort = 0; // Contador de barras consecutivas flotando afuera en Cortos
        private bool sobbLevel1Achieved = false;   // Piso 1 alcanzado (Contrato 1 cerrado, BE armado)
        private bool sobbLevel2Achieved = false;   // Piso 2 alcanzado (Contrato 2 cerrado, Banda 3.5 anclada)
        private bool sobbLevel3ChokeActive = false;// Piso 3 activo (Modo Ahogo para Contrato 3 Runner)

        // === VARIABLES DEL AS 3: RATCHET v7.0 (SWING SURFER DE EXPANSIÓN BIDIRECCIONAL MULTICONTRATO) ===
        private double ratchetInitialSlPrice = 0.0;     // SL inicial fijado bajo Swing Low (Largos) o sobre Swing High (Cortos)
        private int    ratchetPisoConquistado = 0;      // 0 = Inicial, 1 = Midline conquistada, 2 = Banda 1.75 conquistada, 3 = Banda 3.5 conquistada
        private bool   ratchetChokeActive = false;      // Modo ahogo ceñido activo (4 ticks del extremo)
        private int    ratchetLastSwingLowBar = -1;     // Barra del último swing low procesado para evitar re-entradas en el mismo pivote
        private int    ratchetLastSwingHighBar = -1;    // Barra del último swing high procesado para evitar re-entradas en el mismo pivote
        private bool   ratchetC1Exited = false;         // Contrato 1 (El Cajero) liquidado en Tranca + Bonus
        private bool   ratchetC2Exited = false;         // Contrato 2 (El Francotirador) liquidado en Banda 3.5 + 2 ticks
        private int    ratchetStartingZone = 0;         // 0 = Zona Opuesta (<= Midline o >= Midline), 1 = Zona Media (Midline a Azul), 2 = Modo Cohete (> Azul o < Azul)
        private int    ratchetEntryBar = -1;            // Barra absoluta en la que entró la posición de Ratchet (v7.0)
        private bool   ratchetEarlySwingPassed = false; // Flag para indicar que superó la prueba de Swing Temprano (v7.0)
        private int    ratchetLongCooldownUntilBar = -1;// Barra hasta la cual están bloqueadas las compras Long tras stop/aborto (v7.0)
        private int    ratchetShortCooldownUntilBar = -1;// Barra hasta la cual están bloqueadas las ventas Short tras stop/aborto (v7.0)
        private int    ratchetEntryQty = 1;             // v9.0: Cantidad original de contratos de la entrada Ratchet (1=Cajero, 2=Cajero+3.5, 3=Full)
        private double ratchetCajeroTpPrice = 0.0;      // v9.0: Precio TP Limit de El Cajero para modos de 1 y 2 contratos
        private double ratchetCurrentStopPrice = 0.0;   // v10.0: Precio del Stop Loss físico activo en el broker (SetStopLoss)
        private bool   ratchetGlobalBeActivated = false;// v10.0: Bandera que confirma que C2/C3 ya subieron a Break-Even Global con Colchón
        // v9.1: Pre-armado para confirmación en Barra 5 tras Swing(4)
        private bool   ratchetWait5LongArmed = false;
        private int    ratchetWait5LongExpireBar = -1;
        private int    ratchetWait5LongSwingBar = -1;
        private double ratchetWait5LongSwingPrice = 0.0;
        private bool   ratchetWait5LongEsPivoteExterior = false;
        private bool   ratchetWait5ShortArmed = false;
        private int    ratchetWait5ShortExpireBar = -1;
        private int    ratchetWait5ShortSwingBar = -1;
        private double ratchetWait5ShortSwingPrice = 0.0;
        private bool   ratchetWait5ShortEsPivoteExterior = false;

        // === VARIABLES DEL AS 5: EXTREMO A EXTREMO (PROPUESTA-C7 - 1 CONTRATO) ===
        private int    extremoLastSwingLowBar = -1;
        private int    extremoLastSwingHighBar = -1;
        private int    extremoCooldownUntilBar = -1;
        private double extremoInitialSlPrice = 0.0;
        private double extremoCurrentStopPrice = 0.0;
        private bool   extremoBeActivated = false;
        private int    extremoBeArmedBar = -1;
        private bool   extremoChokeActive = false;
        private bool   extremoWait5LongArmed = false;
        private int    extremoWait5LongExpireBar = -1;
        private int    extremoWait5LongSwingBar = -1;
        private double extremoWait5LongSwingPrice = 0.0;
        private bool   extremoWait5ShortArmed = false;
        private int    extremoWait5ShortExpireBar = -1;
        private int    extremoWait5ShortSwingBar = -1;
        private double extremoWait5ShortSwingPrice = 0.0;

        // === VARIABLES DEL AS 4: CASCADA (CAZADOR DE RÁPIDOS POR PENDIENTE NORMALIZADA + CANDADO SUELO $50) ===
        private int barsCascadaShortCount = 0;     // Barras con EMA200 > Upper 3.5 + 4 ticks (conteo de fondo)
        private int barsCascadaLongCount  = 0;     // Barras con EMA200 < Lower 3.5 - 4 ticks (conteo de fondo)
        private bool cascadaCycleLongFired  = false; // Bandera de 1 solo tiro por impulso en Largos (Anti-compras en techos)
        private bool cascadaCycleShortFired = false; // Bandera de 1 solo tiro por impulso en Cortos (Anti-ventas en suelos)
        private bool isCascadaLockActive  = false; // Candado activado (salida en Banda 1.75 favorable con suelo mínimo de +$50 USD)
        private bool cascadaC1Achieved    = false; // Contrato 1 cerrado a +8 ticks (BE armado)
        private bool cascadaC2Achieved    = false; // Contrato 2 cerrado a +16 ticks
        private bool cascadaChokeActive   = false; // Contrato 3 Runner en Modo Ahogo (8 ticks)
        private int  cascadaTradesToday   = 0;     // Contador de disparos de Cascada en la sesión diaria actual
        private bool cascadaHasWonToday   = false; // Bandera: Cascada ya cobró un trade ganador hoy (Pisar Suave liberado)
        private DateTime cascadaQuarantineEndTime = DateTime.MinValue; // Fin de la cuarentena tras victoria (>= $180 USD netos)
        private int cascadaConsecutiveSlopeBarsLong  = 0; // Barras consecutivas con Pendiente Normalizada >= +0.15 (v12.0)
        private int cascadaConsecutiveSlopeBarsShort = 0; // Barras consecutivas con Pendiente Normalizada <= -0.15 (v12.0)
        private bool cascadaEnteredOutside           = false; // Bandera: trade de Cascada disparó en sobreextensión fuera de Banda 3.5 (> CascadaOutsideThresholdTicks)
        private double cascadaOutsideInitialSl       = 0.0;   // Precio de SL inicial anclado en la Banda 3.5 para salida rápida en ruptura fallida
        private bool cascadaSecondChanceLongAvailable  = false; // Bandera v14.2: Habilita 1 único Segundo Boleto en Largo tras salida por mecha sin $180
        private bool cascadaSecondChanceShortAvailable = false; // Bandera v14.2: Habilita 1 único Segundo Boleto en Corto tras salida por mecha sin $180
        private bool cascadaSecondChanceLongUsed       = false; // Bandera v14.2: Garantiza máximo 1 Segundo Boleto por ciclo alcista
        private bool cascadaSecondChanceShortUsed      = false; // Bandera v14.2: Garantiza máximo 1 Segundo Boleto por ciclo bajista
        private int cascadaLastExitBar                 = -999;  // Barra donde cerró el último trade de Cascada para enfriamiento obligatorio de >= 5 barras
        private bool cascadaClimaxUpperReached         = false; // Bandera v4.2: Memoria de Clímax (precio superó CascadaMaxOutsideTicks). Veta compras en el camino de regreso.
        private bool cascadaClimaxLowerReached         = false; // Bandera v4.2: Memoria de Clímax (precio superó CascadaMaxOutsideTicks en cortos). Veta ventas en el camino de regreso.
        private bool cascadaReachedOutsideBigBand      = false; // Indica si el trade alcanzó o rompió hacia afuera de la Banda Grande 3.5
        private int lastCascadaDirection               = 0;     // Dirección de Cascada: 1 = Long, -1 = Short
        private int entryBarGlobal                     = -1;    // Barra donde se ejecutó la entrada activa

        // Tracking de MFE/MAE de la posición activa
        private double entryPriceGlobal = 0.0;
        private double highestPriceSinceEntry = 0.0;
        private double lowestPriceSinceEntry = double.MaxValue;

        // === ESCUDO DIARIO Y GESTIÓN DE RIESGO DE CUENTA (TRAILING INFINITO) ===
        private double dailyRealizedPnL = 0.0;
        private int consecutiveLosses = 0;
        private bool isDailyLocked = false;
        private string dailyLockReason = string.Empty;
        private int lastSessionDate = 0;
        private double currentDailyFloor = -800.0; // Piso de pérdida en vivo (Calibrado a -$800 ES / -$80 MES)
        private int currentDailyTier = 0;          // 0 = Base (-$800), 1 = Piso 1 (+$300), 2 = Piso 2 (+$550), 3 = Trailing Infinito
        private double peakDailyClosedPnL = 0.0;   // Máximo PnL diario cerrado para arrastre del Trailing Infinito
        private int activeTradeContracts = 3;      // Contratos asignados dinámicamente según el margen del piso (v10.1: 3 por defecto)

        // === TRANCA DE ADAMANTIUM (GARRAS DE WOLVERINE & FILTRO ANTI-ASFIXIA) ===
        private bool   trancaActive = false;         // Bandera: ¿Se activó la tranca de adamantium en este trade?
        private double trancaPrice = 0.0;            // Precio del Stop de adamantium que asegura el nuevo escalón neto
        private double trancaBonusPrice = 0.0;       // Precio del TP Sprint Bonus (+ $100 extra)
        private double trancaMilestoneLevel = 0.0;   // Nivel del escalón conquistado ($400, $600 o $900)
        private int    trancaArmedBar = -1;          // Barra donde se clavó la Tranca para evitar falso autodisparo en misma vela

        // === INJERTOS v14.4: FRANCO-TIRADOR T1 & CLÍMAX RATCHET ASFIXIANTE T2+ ===
        private bool   isClimaxRatchetActive = false; // Bandera activa cuando cualquier trade alcanza Clímax
        private double climaxPeakPrice = 0.0;        // Precio pico extremo (máximo en Long / mínimo en Short) para anclar el Ratchet

        // === FACTOR MULTIPLICADOR (AUTO-ADAPTACIÓN MINI ES VS MICRO MES) ===
        private double instrumentMultiplier = 1.0; // 1.0 para ES, 0.1 para MES
        private bool isMicroInstrument = false;

        // === CONTROL DE ALERTAS SONORAS DE SESIÓN ===
        private bool soundRthPlayed = false;
        private bool soundEarlyWinPlayed = false;
        private bool soundDailyLockPlayed = false;
        private bool soundLunchCutoffPlayed = false;
        private bool soundQuarantineStartPlayed = false;
        private bool soundQuarantineEndPlayed = false;

        // === INDICADORES EN MEMORIA (SIN DIBUJAR POR REGLA AGENTS.md) ===
        private TEMA tema9;
        private EMA ema200;
        private KeltnerChannel keltnerBig;   // Canal Exterior (52, 3.5)
        private KeltnerChannel keltnerSmall; // Canal Interior (52, 1.75)
        private ATR atr14;                   // ATR 14 para Normalización Institucional de Pendientes LinReg
        private ADX adx14;                   // ADX 14 para filtro anti-trampa en As 5 (Extremo a Extremo)
        private Swing swing4;                // Indicador Swing nativo para Ratchet v2.0
        private Swing swingExtremo;          // Indicador Swing dedicado para As 5 (Extremo a Extremo)

        // === INTERFAZ WPF (BOTÓN DE PÁNICO) ===
        private System.Windows.Controls.Button panicButton;
        private bool isStrategyActive = false; // Siempre inicia en PAUSADO en tiempo real
        private Chart chartWindow;
        private bool isSubscribedToKeys = false;
        private int lastReportedTradeCount = 0;

        // === INTEGRACIÓN SOLO LECTURA CON JOURNAL WEB (OPCIÓN B + C) ===
        private Tick610_JournalExporter    journalExporter               = new Tick610_JournalExporter();
        private int                        lastJournalExportedTradeCount = 0;
        private Dictionary<string, object> activeCampaignTelemetry       = null;
        private List<string>               activeCampaignAutoTags        = new List<string>();
        private string                     activeCampaignContextNote     = string.Empty;
        private string                     activeCampaignSetupName       = "General";
        private string                     activeCampaignDirection       = "LONG";
        private bool                       activeCampaignGlobalBeFired   = false;
        private bool                       activeCampaignIsSecondTicket  = false;

        #endregion

        #region Inicialización y Configuración
        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description                                 = string.Format("Estrategia Institucional Cascada Vega ES/MES v{0} en 610 Ticks. Selector 1/2/3 Contratos, BE Global con Colchón, Stop Real Broker y Blindaje EMA.", STRATEGY_VERSION);
                Name                                        = "Tick610_CascadaVegaES";
                Calculate                                   = Calculate.OnBarClose;
                EntriesPerDirection                         = 3; // Permite hasta 3 contratos por dirección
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
                RealtimeErrorHandling                       = RealtimeErrorHandling.IgnoreAllErrors; // Resiliencia total
                StopTargetHandling                          = StopTargetHandling.PerEntryExecution;
                BarsRequiredToTrade                         = 200;
                IsInstantiatedOnEachOptimizationIteration   = true;
                IncludeCommission                           = true; // Comisiones Lifetime descontadas ($4.36 ES / $1.04 MES)

                // Propiedades Generales
                Version                                     = string.Format("{0} (MES / ES) - Cascada Vega", STRATEGY_VERSION);

                // Horario RTH estricto (Nueva York EST - 09:35 AM por defecto con control manual v10.0)
                StartTime                                   = 93500;  // 09:35 AM EST (Habilitado desde apertura temprana; inicia pausado para decisión manual)
                StopEntriesTime                             = 154500; // 03:45 PM EST (Bloqueo de nuevas entradas)
                ForceCloseTime                              = 160000; // 04:00 PM EST (Liquidación obligatoria)

                // Gestión de Contratos del Escuadrón (v10.1: 3 contratos por defecto: C1 Banda 1.75 + C2 Banda 3.5 + C3 Astronauta)
                Contracts                                   = 3;      // 1 = Cajero Solitario | 2 = Cajero + Banda 3.5 | 3 = Escuadrón Completo (Cajero + 3.5 + Astronauta)

                // Parámetros de Indicadores
                TemaPeriod                                  = 9;
                EmaPeriod                                   = 200;
                KeltnerPeriod                               = 52;
                KeltnerBigMult                              = 3.5;
                KeltnerSmallMult                            = 1.75;

                // Parámetros del As 1: Z1-100Bar (Golazo Sincronizado EMA200 a Línea Media en 40 Barras + Escalonamiento 3 Fases)
                MinCrossTicks                               = 2.3;    // Penetración mínima de cruce real
                MinBarsZona1                                = 100;    // 100 barras obligatorias de compresión previa
                Z1MaxBarsToMidline                          = 40;     // Ventana máxima de 40 barras para que EMA 200 toque la Línea Media tras el cruce
                Z1MaxZone0Ticks                             = 10;     // Límite máximo de ticks en Zona 0 (no más de 10 ticks sobre/bajo Banda 3.5)
                Zone1Tp1Ticks                               = 8;      // C1 TP (+8 ticks = $100 ES / $10 MES) -> Pasa a BE +1tk
                Zone1Tp2Ticks                               = 16;     // C2 TP (+16 ticks = $200 ES / $20 MES) -> Meta de Expansión
                Zone1ChokeTicks                             = 8;      // C3 Runner Ahogo a 8 ticks del High/Low
                SlOffsetTicks                               = 2;      // Offset de respiro en ticks para el Stop Loss
                MinSafetySlTicks                            = 8;      // Colchón mínimo de seguridad inicial

                // Parámetros del As 2: SOBB (SurferOutBigBanda) - Monocontrato Quirúrgico con Oxígeno Estructural
                SobbRequiredFloatingBars                    = 2;      // Barras mínimas consecutivas 100% flotando afuera para confirmar fuga (2 barras por defecto)
                SobbMaxFloatingBarsWindow                   = 3;      // Ventana máxima de barras consecutivas afuera para gatillar (máx 3 barras antes de cancelar)
                SobbTp1Ticks                                = 10;     // Escalón 1: +10 ticks ($125 ES / $12.50 MES) - Pasa Stop a Break-Even + 1tk
                SobbTp2Ticks                                = 20;     // Escalón 2: +20 ticks ($250 ES / $25.00 MES) - Meta de Expansión
                SobbMaxSlTicks                              = 24;     // Tope de seguridad máximo para SL Estructural (24 ticks = 6 pts = $300 ES / $30 MES)
                SobbChokeThresholdTicks                     = 30;     // Escalón 3: +30 ticks ($375 ES / $37.50 MES) - Activa Modo Ahogo
                SobbChokeTicks                              = 8;      // Distancia ceñida pegada al High/Low para el trailing del Runner

                // Parámetros del As 3: Ratchet v10.0 (Swing Surfer de Expansión Porcentual Multicontrato)
                RatchetEnabled                              = true;   // Activar As 3 Ratchet v10.0
                RatchetShortsEnabled                        = true;   // Activar Ratchet en Cortos
                RatchetSwingStrength                        = 4;      // Fuerza de barras del Swing (4 por defecto)
                RatchetSlOffsetTicks                        = 2;      // Offset de SL en ticks debajo de Swing Low / sobre Swing High (2 ticks por defecto)
                RatchetMaxSlTicks                           = 24;     // Tope máximo de seguridad inicial para Ratchet (24 ticks = 6 pts = $300 ES / $30 MES)
                RatchetChokeOutsideTicks                    = 12;     // Ticks por fuera de Banda Grande 3.5 para activar Fase 4 Choke Parabólico (12 ticks v10.0)
                RatchetChicleTicks                          = 4;      // Trailing ceñido del Chicle Parabólico en Fase 4 (4 ticks del extremo)
                RatchetC2UpperBigOffsetTicks                = 0;      // Offset en ticks sobre Banda 3.5 para liquidar Contrato 2 (0 ticks = toque exacto Banda 3.5 v10.0)
                RatchetMinLowSeparationTicks                = 6;      // Separación mínima en ticks entre la vela 4 y el Swing (6 ticks = 1.5 pts v10.0)
                RatchetMaxSeparationPercent                 = 47.5;   // Filtro Anti-Persecución Porcentual base: máx 47.5% del ancho total del canal (override 65% en Zona Media/Barra 5 v10.0)
                RatchetHealthCheckEnabled                   = true;   // Activar Chequeo de Salud / Salida por Asfixia (activo por defecto v10.0)
                RatchetHealthCheckBars                      = 10;     // Barras en la posición para evaluar Chequeo de Salud (10 barras por defecto)
                RatchetHealthCheckMaxPnlTicks               = 4;      // Ganancia máxima en ticks para considerar estancamiento (4 ticks = 1 pt por defecto)
                RatchetLossCooldownBars                     = 40;     // Barras de enfriamiento obligatorio tras Stop Loss o Aborto (40 barras por defecto)
                RatchetEarlySwingAbortEnabled               = true;   // Activar Aborto Temprano por Swing Prematuro (v10.0)
                RatchetEarlySwingMaxBars                    = 10;     // Ventana de barras tras la entrada para evaluar Swing Prematuro (10 barras de respiro v10.0)
                RatchetEarlySwingConfirmTicks               = 0;      // Margen de tolerancia en ticks para confirmar quiebre de Swing (0 ticks por defecto v10.0)
                RatchetAbortoCunaEnabled                    = false;  // Freno de Emergencia Aborto en Cuna (false en v10.0 oficial: evita cortar retests válidos del Swing)
                RatchetCunaMaxBars                          = 4;      // Ventana máxima de barras para evaluar muerte en la cuna (2 a 4 barras v10.0)
                RatchetMinSwingDepthPercent                 = 15.0;   // Filtro A: Penetración mínima del 15% del espesor de Zona 1 adentrado desde Banda 1.75 (v10.0)
                RatchetEmaMinSeparationPercent              = 5.0;    // Filtro B1: Separación mínima de EMA 200 de al menos 5% del canal fuera de Banda 1.75 (v10.0)
                RatchetEmaMinSlopeThreshold                 = 0.01;   // Filtro B2: Umbral mínimo de pendiente normalizada LinReg/ATR de EMA 200 (>= +0.01 Long, <= -0.01 Short v10.0)
                RatchetMinTemaSlope                         = 0.67;   // Filtro Inercia TEMA 9: Pendiente mínima de 0.67 pts/barra desde el Swing para autorizar disparo (v10.0)
                RatchetStrictPeldanoEnabled                 = false;  // Peldaño Estricto en Vela 4: False por defecto = Solo quiebre direccional, permitiendo mechas contrarias (v10.0)
                RatchetRequireOriginZoneOnly                = true;   // Filtro Mayorista / Solo Descuento: True = Prohíbe compras sobre Midline y ventas bajo Midline (v10.0)
                RatchetCajeroTargetTicks                    = 18;     // v10.0: Meta de cobro Limit fallback para El Cajero en modos 1 y 2 contratos (18 ticks = +$22.50 USD MES)
                RatchetGlobalBeEnabled                      = true;   // v10.0: Activar Break-Even Global con Colchón para C2/C3 apenas cobre C1
                RatchetBeCommissionBufferTicks              = 3;      // v10.0: Ticks reservados de C1 para comisiones al calcular BE Global (3 ticks = $3.75 USD MES)
                RatchetBeMaxCushionTicks                    = 10;     // v10.0: Colchón máximo de respiro detrás de la entrada en BE Global (10 ticks)
                RatchetUseBrokerStopOrder                   = true;   // v10.0: Colocar Stop Loss físico real en el broker (SetStopLoss) para evitar deslizamientos OnBarClose

                // 00. Laboratorio / Switches A-B (v10.0 Oficial — Configuración Ganadora Validada en Strategy Analyzer)
                RatchetCandleConfirmMode                    = RatchetCandleConfirmModeEnum.WaitBar5_V4V5;
                RatchetAllowMiddleZone                      = true;
                RatchetMaxSeparationOverridePct             = 65.0;
                RatchetMinPreMidlineTicks                   = 4.0;
                RatchetMinRoomToBand35Ticks                 = 20.0;
                RatchetUseMidlineSlInMiddleZone             = false;
                RatchetC1TpAtBand175                        = true;
                RatchetC1MfeBeEnabled                       = false;
                RatchetModern3ContractsMode                 = true;   // v10.1 Oficial: 3 Ctos independientes (_C1 1.75 + BE Global + _C2 3.5 + _C3 Choke)

                // Parámetros del As 5: Extremo a Extremo (PROPUESTA-C7 - 1 Contrato, apagado por defecto para paridad con v10.1)
                ExtremoEnabled                              = false;
                ExtremoSwingStrength                        = 4;
                ExtremoEmaMode                              = ExtremoEmaFilterModeEnum.ContraEma200_Afuera175;
                ExtremoMaxAdx                               = 32.0;
                ExtremoRequireAdxFalling                    = false;
                ExtremoMaxChannelSlope                      = 0.15;
                ExtremoWaitBar5                             = false;
                ExtremoRequirePreMidline                    = false;
                ExtremoMinRoomToTargetTicks                 = 20.0;
                ExtremoSlOffsetTicks                        = 2;
                ExtremoMaxSlTicks                           = 28;
                ExtremoMoveBeAtMidline                      = true;
                ExtremoTargetMode                           = ExtremoTargetModeEnum.Banda35Opuesta;
                ExtremoTargetOffsetTicks                    = 0;
                ExtremoCooldownBars                         = 20;

                // Parámetros del As 4: Cascada (Cazador de Rápidos por Pendiente Normalizada + Candado Suelo $50)
                CascadaEnabled                              = true;   // Activar As 4 Cascada Surfer (v10.0)
                CascadaModoOperativo                        = CascadaModoEnum.SoloApertura; // Modo: SoloApertura (Francotirador 10:00-10:10 AM) o TodoElDia (v10.0)
                CascadaVentanaMinutos                       = 10;     // Ventana en minutos para modo SoloApertura (10 min por defecto: 10:00 a 10:10 AM v10.0)
                CascadaMaxTradesApertura                    = 1;      // Máximo número de disparos en ventana de apertura (1 trade por defecto v10.0)
                CascadaStartTime                            = 100000; // 10:00 AM EST - Sincronizado con apertura institucional 10:00 AM
                CascadaFirstEntryContracts                  = 1;      // Modo exploratorio (1 contrato)
                CascadaMinBars                              = 25;     // 25 barras consecutivas requeridas (compatibilidad)
                CascadaSlopeConfirmBars                     = 2;      // Barras consecutivas requeridas con Pendiente Normalizada >= Umbral (2 por defecto)
                CascadaTemaLinRegBars                       = 3;      // Barras de lookback para Pendiente LinReg de TEMA 9 (3 por defecto)
                CascadaAntiHookMinDistanceTicks             = 10;     // Módulo 1: Mínimo 10 ticks de pista libre frente a un Swing High/Low en zona de sobrecompra/sobreventa
                CascadaSecondTicketCooldownBars             = 10;     // Enfriamiento de barras tras salida para habilitar 2do boleto quirúrgico (10 barras por defecto)
                CascadaLockTriggerDollars                   = 25.0;   // Umbral de MFE en USD para activar Candado ($25 MES / $250 ES)
                CascadaMaxSlTicks                           = 24;     // Tope máximo de seguridad estructural inicial (24 ticks = 6 pts = $30 MES / $300 ES)
                CascadaBigWinThresholdDollars               = 18.0;   // Umbral de ganancia neta en bolsillo para activar Cuarentena de Saciedad ($18 MES / $180 ES)
                CascadaQuarantineMinutes                    = 10;     // Minutos de cuarentena/congelamiento de Cascada tras victoria (10 min oficial)
                CascadaTp1Ticks                             = 8;      // (Compatibilidad NT8)
                CascadaTp2Ticks                             = 16;     // (Compatibilidad NT8)
                CascadaChokeTicks                           = 8;      // (Compatibilidad NT8)
                CascadaSlopeThreshold                       = 0.16;   // Umbral base de arranque de pendiente (0.1600 v10.0)
                CascadaSlopeTriggerThreshold                = 0.17;   // MEJORA 1: Umbral de gatillo barra >= 2 (0.1700 institucional v10.0)
                CascadaFiltroMacroEstricto                  = false;  // Check desactivado por defecto (Modo Dinámico: Precio vs EMA200 y Midline)
                CascadaOutsideThresholdTicks                = 8;      // Margen de ticks fuera de Banda 3.5 (>= 8 ticks activa SL Oxígeno en Sobreextensión; < 8 ticks tratada como adentro con SL Línea Media)
                CascadaMaxOutsideTicks                      = 27;     // MEJORA 2: Techo Máximo Exterior (<= 27 ticks fuera de Banda 3.5; más allá se cancela v10.0)
                CascadaOutsideSlTicks                       = 12;     // Oxígeno de Stop Loss para tiros en sobreextensión exterior (12 ticks = 3.0 pts = -$15 MES / -$150 ES)
                CascadaExitOnCloseOnly                      = true;   // Salida estricta por cierre de vela Close[0] en Banda 1.75 (ignora mechas de absorción/rechazo intra-vela)
                CascadaBandOffsetTicks                      = 0;      // Respiro en ticks más allá de la Banda 1.75 (0 ticks por defecto con cierre de vela Close[0])
                SobbSlopeThreshold                          = 0.12;   // Umbral de Pendiente Normalizada LinReg/ATR para SOBB (0.12)
                Zona1SlopeThreshold                         = 0.15;   // Umbral de Pendiente Normalizada LinReg/ATR para Z1-100Bar (0.15)

                // Escudo Diario de Cuenta (Trailing Diario Infinito - Calibración Base MES: -$65 USD para 2.5 - 3 Vidas)
                UseDailyManagement                          = true;   // Activar Cortacircuito y Trailing Diario
                DailyLossLimit                              = 65.0;   // Cortacircuito calibrado a -$65 MES / -$650 ES (2.5 a 3 vidas holgadas)
                DailyGoal_Piso1                             = 40.0;   // Meta Escalón 1: +$40 MES / +$400 ES (Piso a +$25 MES)
                DailyFloor_Piso1                            = 25.0;   // Piso protegido Escalón 1: +$25 MES / +$250 ES
                DailyGoal_Piso2                             = 60.0;   // Meta Escalón 2: +$60 MES / +$600 ES (Piso a +$50 MES)
                DailyFloor_Piso2                            = 50.0;   // Piso protegido Escalón 2: +$50 MES / +$500 ES
                DailyGoal_Piso3                             = 90.0;   // Umbral Modo Dulce: +$90 MES / +$900 ES (Activa Trailing Infinito)
                DailyTrailingGiveback                       = 15.0;   // Colchón de retroceso permitido del pico ganado ($15 MES / $150 ES)
                MaxConsecutiveLosses                        = 3;      // Regla de 3 Strikes por Operación Global
                UseTier1LunchCutoff                         = true;   // Activar Victoria Temprana en Escalón 1 a las 12:00 PM EST
                Tier1CutoffTime                             = 120000; // 12:00 PM EST (Hora de corte de mediodía institucional v12.0)
                UseTrancaUniversal                          = true;   // Activar Tranca de Adamantium Universal en cada escalón
                TrancaOnlyFromTier2                         = true;   // Pista libre en piso inicial: solo clava tranca desde Escalón 2 ($60+) y Modo Dulce ($90)
                TrancaBonusDollars                          = 10.0;   // Dólares de Sprint Bonus tras clavar la tranca ($10 MES / $100 ES)
                TrancaSafetyDollars                         = 1.0;    // Colchón de seguridad para comisiones ($1 MES / $10 ES)
                MinTrancaDistanceDollars                    = 12.5;   // Filtro Anti-Asfixia: Mínimo $12.5 MES (10 ticks / $125 ES) de pista para armar tranca
                TrancaConquestBufferDollars                 = 5.0;    // Colchón Conquista Adamantium: Penetración de $5 MES (4 ticks / $50 ES) para validar fuerza real
                TrancaAnchorDollars                         = 2.0;    // Anclaje de Titanio sobre el Escalón: +$2 MES ($42, $62, $92 en MES / $20 ES)

                // Injerto 1: Franco-Tirador Trade 1 (TP Fijo v1.0)
                UseT1FixedTp                                = true;   // Activar Take Profit Fijo de Franco-Tirador exclusivo para Trade 1
                T1FixedTpDollars                            = 47.0;   // Meta fija en Trade 1 ($47 MES = 38 ticks / $470 ES)

                // Injerto 2: Clímax Ratchet Asfixiante en Trades Posteriores (v1.0)
                UseClimaxRatchet                            = true;   // Activar Clímax Ratchet en trades posteriores (Trade 2+)
                ClimaxTriggerDollars                        = 30.0;   // Umbral de ganancia en USD ($30 MES / $300 ES oficial)
                ClimaxRatchetOffsetTicks                    = 3;      // Respiro de 3 ticks detrás del precio pico (0.75 pts = $3.75 MES / $37.50 ES v7.0)

                // Injerto 3: Victoria Temprana en Trade 1 (v1.0)
                UseEarlyWinT1                               = true;   // Activar Victoria Temprana en Trade 1
                EarlyWinT1GoalDollars                       = 45.0;   // Meta $45 MES / $450 ES

                // Sistema de Alertas Sonoras de Campanas y Estados
                UseSoundAlerts                              = true;   // Activar notificaciones sonoras nativas
                SoundRthOpen                                = "Announcement.wav";         // Apertura RTH 9:50 AM EST
                SoundEarlyWin                               = "TargetFilled.wav";         // Victoria Temprana / Meta cerrada (A esquiar ⛷️)
                SoundDailyLock                              = "ConnectionLost.wav";       // Cortacircuito / Strikes / Candado de protección
                SoundLunchCutoff                            = "Alert2.wav";               // Corte de Mediodía 12:00 PM EST
                SoundQuarantineStart                        = "Alert4.wav";               // Inicio Cuarentena de Saciedad (10 min)
                SoundQuarantineEnd                          = "AutoTrail.wav";            // Fin Cuarentena de Saciedad (Rearme)

                // Integración Automática Journal Web (Checkbox en FALSE por defecto)
                OutputTab                                   = PrintTo.OutputTab1;
                EnableJournalExport                         = false;
                JournalEndpointUrl                          = "http://localhost:3000/api/ingest";
                JournalInboxPath                            = @"C:\Users\carlo\ProyectosCarlos\TradingJournalWeb\data\inbox";
            }
            else if (State == State.DataLoaded)
            {
                // Enrutar salidas Print() hacia la pestaña Output configurada (OutputTab1 por defecto)
                PrintTo = OutputTab;

                // Auto-Detección de Instrumento (Mini ES vs Micro MES)
                isMicroInstrument = Instrument.MasterInstrument.Name.Contains("MES");
                instrumentMultiplier = isMicroInstrument ? 0.10 : 1.0;

                // Si es Micro MES, escalamos proporcionalmente los umbrales en dólares por defecto
                if (isMicroInstrument)
                {
                    DailyLossLimit        = 65.0;
                    DailyGoal_Piso1       = 40.0;
                    DailyFloor_Piso1      = 25.0;
                    DailyGoal_Piso2       = 60.0;
                    DailyFloor_Piso2      = 50.0;
                    DailyGoal_Piso3       = 90.0;
                    DailyTrailingGiveback = 15.0;
                    CascadaLockTriggerDollars = 25.0;
                    CascadaBigWinThresholdDollars = 18.0;
                    TrancaBonusDollars    = 10.0;
                    TrancaSafetyDollars   = 1.0;
                    MinTrancaDistanceDollars = 12.5;
                    TrancaConquestBufferDollars = 5.0;
                    TrancaAnchorDollars = 2.0;
                    T1FixedTpDollars      = 47.5;
                    ClimaxTriggerDollars  = 30.0;
                    EarlyWinT1GoalDollars = 45.0;
                    currentDailyFloor     = -DailyLossLimit;
                    Print(string.Format("=== [PAS] INSTRUMENTO MICRO (MES) DETECTADO === Valores calibrados a MES. Cortacircuito: -${0:F2} | Escalón 1: +${1:F2} (Piso +${2:F2}) | Escalón 2: +${3:F2} (Piso +${4:F2}) | Modo Dulce Trailing: +${5:F2} (Giveback ${6:F2})",
                        DailyLossLimit, DailyGoal_Piso1, DailyFloor_Piso1, DailyGoal_Piso2, DailyFloor_Piso2, DailyGoal_Piso3, DailyTrailingGiveback));
                }
                else
                {
                    // Si corre en Mini ES y los valores están en los defaults de Micro MES, se auto-escalan x10 a ES
                    if (DailyLossLimit == 65.0) DailyLossLimit = 650.0;
                    if (DailyGoal_Piso1 == 40.0) DailyGoal_Piso1 = 400.0;
                    if (DailyFloor_Piso1 == 25.0) DailyFloor_Piso1 = 250.0;
                    if (DailyGoal_Piso2 == 60.0) DailyGoal_Piso2 = 600.0;
                    if (DailyFloor_Piso2 == 50.0) DailyFloor_Piso2 = 500.0;
                    if (DailyGoal_Piso3 == 90.0) DailyGoal_Piso3 = 900.0;
                    if (DailyTrailingGiveback == 15.0) DailyTrailingGiveback = 150.0;
                    if (CascadaLockTriggerDollars == 25.0) CascadaLockTriggerDollars = 250.0;
                    if (CascadaBigWinThresholdDollars == 18.0) CascadaBigWinThresholdDollars = 180.0;
                    if (TrancaBonusDollars == 10.0) TrancaBonusDollars = 100.0;
                    if (TrancaSafetyDollars == 1.0) TrancaSafetyDollars = 10.0;
                    if (MinTrancaDistanceDollars == 12.5) MinTrancaDistanceDollars = 125.0;
                    if (TrancaConquestBufferDollars == 5.0) TrancaConquestBufferDollars = 50.0;
                    if (TrancaAnchorDollars == 2.0) TrancaAnchorDollars = 20.0;
                    if (T1FixedTpDollars == 47.0 || T1FixedTpDollars == 47.5) T1FixedTpDollars = 470.0;
                    if (ClimaxTriggerDollars == 30.0) ClimaxTriggerDollars = 300.0;
                    if (EarlyWinT1GoalDollars == 45.0) EarlyWinT1GoalDollars = 450.0;

                    currentDailyFloor = -DailyLossLimit;
                    Print(string.Format("=== [PAS] INSTRUMENTO ESTÁNDAR (ES) DETECTADO === Cortacircuito: -${0:F2} | Escalón 1: +${1:F2} (Piso +${2:F2}) | Escalón 2: +${3:F2} (Piso +${4:F2}) | Modo Dulce Trailing: +${5:F2} (Giveback ${6:F2})",
                        DailyLossLimit, DailyGoal_Piso1, DailyFloor_Piso1, DailyGoal_Piso2, DailyFloor_Piso2, DailyGoal_Piso3, DailyTrailingGiveback));
                }

                // Instanciamos indicadores en memoria
                tema9        = TEMA(Close, TemaPeriod);
                ema200       = EMA(Close, EmaPeriod);
                keltnerBig   = KeltnerChannel(Close, KeltnerBigMult, KeltnerPeriod);
                keltnerSmall = KeltnerChannel(Close, KeltnerSmallMult, KeltnerPeriod);
                atr14        = ATR(14);
                adx14        = ADX(14);
                swing4       = Swing(RatchetSwingStrength);
                swingExtremo = Swing(ExtremoSwingStrength);

                // Configurar exportador de solo lectura (si ChartControl == null, auto-bloquea envío en Backtest)
                lastJournalExportedTradeCount = (SystemPerformance != null && SystemPerformance.AllTrades != null) ? SystemPerformance.AllTrades.Count : 0;
                activeCampaignTelemetry       = null;
                activeCampaignAutoTags        = new List<string>();
                activeCampaignContextNote     = string.Empty;
                journalExporter.Configure(
                    EnableJournalExport,
                    JournalEndpointUrl,
                    JournalInboxPath,
                    Account,
                    ChartControl == null,
                    "Tick610_CascadaVegaES",
                    STRATEGY_VERSION,
                    Instrument != null ? Instrument.FullName : "MES",
                    BuildJournalSessionParameters(),
                    OutputTab);

                // En modo Backtest o Strategy Analyzer, se activa automáticamente
                if (ChartControl == null)
                {
                    isStrategyActive = true;
                    Print("Modo Headless (Strategy Analyzer / Backtest) detectado. Estrategia auto-activada.");
                }
            }
            else if (State == State.Historical)
            {
                lastJournalExportedTradeCount = (SystemPerformance != null && SystemPerformance.AllTrades != null) ? SystemPerformance.AllTrades.Count : 0;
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
            if (CurrentBar < Math.Max(BarsRequiredToTrade, EmaPeriod)) return;

            // 1. ACTUALIZACIÓN DE CONTADORES DE MERCADO (HISTÓRICO Y TIEMPO REAL)
            // Es vital que los contadores de acumulación corran en CADA barra (incluso si está pausado
            // o fuera de horario) para que la memoria matemática de 100/150 barras nunca se pierda.
            UpdateMarketCounters();

            // Notificar reloj al exportador solo lectura (ignora State.Historical de precarga)
            if (journalExporter != null)
                journalExporter.NotifyBarTime(Time[0], StartTime, ForceCloseTime, State == State.Realtime);

            // 2. VERIFICACIÓN DE NUEVA SESIÓN DIARIA (RESET DE GESTIÓN DE RIESGO)
            int currentDate = Time[0].Date.DayOfYear;
            if (currentDate != lastSessionDate)
            {
                lastSessionDate = currentDate;
                dailyRealizedPnL = 0.0;
                consecutiveLosses = 0;
                isDailyLocked = false;
                dailyLockReason = string.Empty;
                currentDailyFloor = -DailyLossLimit;
                currentDailyTier = 0;
                peakDailyClosedPnL = 0.0;
                lastReportedTradeCount = (SystemPerformance != null && SystemPerformance.AllTrades != null) ? SystemPerformance.AllTrades.Count : 0;
                
                // Reseteo estricto de memoria acumulativa para evitar arrastres de días previos o pre-mercado
                barsBelowEmaWithoutCross = 0;
                barsAboveEmaWithoutCross = 0;
                z1LongArmed = false;
                z1ShortArmed = false;
                z1WaitingForMidlineLong = false;
                z1MidlineCountdownLong = 0;
                z1WaitingForMidlineShort = false;
                z1MidlineCountdownShort = 0;
                crossUpConsumed = false;
                crossDownConsumed = false;
                lastTemaSide = 0;
                barsCascadaLongCount = 0;
                barsCascadaShortCount = 0;
                cascadaTradesToday = 0;
                cascadaHasWonToday = false;
                cascadaQuarantineEndTime = DateTime.MinValue;
                cascadaCycleLongFired = false;
                cascadaCycleShortFired = false;
                cascadaSecondChanceLongAvailable = false;
                cascadaSecondChanceShortAvailable = false;
                cascadaSecondChanceLongUsed = false;
                cascadaSecondChanceShortUsed = false;
                cascadaLastExitBar = -999;
                cascadaReachedOutsideBigBand = false;
                cascadaConsecutiveSlopeBarsLong = 0;
                cascadaConsecutiveSlopeBarsShort = 0;
                cascadaClimaxUpperReached = false;
                cascadaClimaxLowerReached = false;
                ratchetPisoConquistado = 0;
                ratchetChokeActive = false;
                ratchetLastSwingLowBar = -1;
                ratchetLastSwingHighBar = -1;
                ratchetEntryBar = -1;
                ratchetEarlySwingPassed = false;
                ratchetLongCooldownUntilBar = -1;
                ratchetShortCooldownUntilBar = -1;
                sobbArmedLong = false;
                sobbArmedShort = false;
                sobbHasFloatedLong = false;
                sobbHasFloatedShort = false;
                sobbFloatingBarsCountLong = 0;
                sobbFloatingBarsCountShort = 0;

                // Reseteo de banderas de sonido para la nueva sesión
                soundRthPlayed = false;
                soundEarlyWinPlayed = false;
                soundDailyLockPlayed = false;
                soundLunchCutoffPlayed = false;
                soundQuarantineStartPlayed = false;
                soundQuarantineEndPlayed = false;

                Print(string.Format("==================== NUEVA SESIÓN RTH ({0:MM/dd/yyyy}) ==================== PnL Diario: $0.00 | Piso Inicial: -${1:F2}",
                    Time[0], DailyLossLimit));
            }

            // 2.1 SINCRONIZACIÓN CONTINUA DE TRADES, PNL Y PISOS PROTEGIDOS EN CADA BARRA
            SyncTradesAndStrikes();
            UpdateDailyPnLAndFloors();

            // 3. HORARIO RTH ESTRICTO (09:50 AM - 04:00 PM EST)
            int timeNow = ToTime(Time[0]);
            bool isForceCloseTime = timeNow >= ForceCloseTime;
            bool isTradingTime    = timeNow >= StartTime && timeNow <= StopEntriesTime;

            // Sonido de Apertura RTH a las 09:50 AM EST
            if (timeNow >= StartTime && !soundRthPlayed)
            {
                soundRthPlayed = true;
                PlayStrategySound(SoundRthOpen);
            }

            if (isForceCloseTime)
            {
                if (Position.MarketPosition != MarketPosition.Flat)
                {
                    LiquidateAllMarket("Cierre Forzoso 4:00 PM EST");
                    Print(Time[0] + " - [CIERRE FORZOSO] Posiciones liquidadas por fin de sesión RTH.");
                }
                else
                {
                    SyncTradesAndStrikes();
                    if (journalExporter != null)
                        journalExporter.NotifyForceCloseReached(Time[0], State == State.Realtime);
                }
                ResetAllTradeCounters();
                return;
            }

            // 3.1 CORTACIRCUITO UNIVERSAL A LAS 12:00 PM (APAGADO ESTRICTO DE MEDIODÍA v7.0)
            // Si son las 12:00 PM EST, se apaga la operativa para todos los niveles (incluido Modo Dulce)
            // para evitar operar en la tarde picada o eventos de alta volatilidad (FED/FOMC/Almuerzo) y blindar las ganancias.
            if (UseDailyManagement && UseTier1LunchCutoff && !isDailyLocked && timeNow >= Tier1CutoffTime)
            {
                if (Position.MarketPosition == MarketPosition.Flat)
                {
                    isDailyLocked = true;
                    dailyLockReason = string.Format("CORTE DE OPERATIVA A LAS 12:00 PM (PnL ${0:F2})", dailyRealizedPnL);
                    if (!soundLunchCutoffPlayed)
                    {
                        soundLunchCutoffPlayed = true;
                        PlayStrategySound(SoundLunchCutoff);
                    }
                    Print(string.Format("****************************************************************************************\n" +
                                       "{0} - [ESCUDO DIARIO | CORTE A LAS 12:00 PM EST] Hora actual ({1}) alcanzó las 12:00 PM.\n" +
                                       "PnL Diario Realizado: ${2:F2} USD (Zona {3}). ¡APAGANDO OPERATIVA POR EL RESTO DEL DÍA!\n" +
                                       "No se regala dinero en la tarde sin volumen ni en trampas de la FED o almuerzo. ¡Día cerrado con disciplina!\n" +
                                       "****************************************************************************************",
                        Time[0], timeNow, dailyRealizedPnL, currentDailyTier == 3 ? "Modo Dulce" : (currentDailyTier == 2 ? "Escalón 2" : (currentDailyTier == 1 ? "Escalón 1" : "Base"))));
                    return;
                }
            }

            // 4. ACTUALIZACIÓN DE MFE / MAE CONTINUO
            if (Position.MarketPosition == MarketPosition.Long)
            {
                if (High[0] > highestPriceSinceEntry) highestPriceSinceEntry = High[0];
                // Barra completamente afuera de Banda Grande 3.5 (suelo de la vela por encima del techo 3.5)
                if (Low[0] > keltnerBig.Upper[0]) cascadaReachedOutsideBigBand = true;
            }
            else if (Position.MarketPosition == MarketPosition.Short)
            {
                if (Low[0] < lowestPriceSinceEntry) lowestPriceSinceEntry = Low[0];
                // Barra completamente afuera de Banda Grande 3.5 (techo de la vela por debajo del suelo 3.5)
                if (High[0] < keltnerBig.Lower[0]) cascadaReachedOutsideBigBand = true;
            }

            // 5. CORTACIRCUITO DIARIO EN VIVO ("PUM, ADIÓS") Y PISO EXACTO POR TICKS
            if (UseDailyManagement)
            {
                double unrealizedPnL = 0.0;
                if (Position.MarketPosition != MarketPosition.Flat)
                {
                    unrealizedPnL = Position.GetUnrealizedProfitLoss(PerformanceUnit.Currency, Close[0]);
                }
                double totalDailyFloatingPnL = dailyRealizedPnL + unrealizedPnL;

                // CORTACIRCUITO DE PISO EXACTO EN TIEMPO REAL (v13.2 ANTI-ASFIXIA):
                // En Modo Dulce (currentDailyTier >= 3), el piso de $900 es sagrado y liquida en el tick exacto.
                // En Escalón 1 y 2 (Tier 1 y 2), no se estrangula al tick para dar respiro natural de oxígeno (12tk);
                // la protección de piso en Tier 1 y 2 se evalúa al cierre de la posición en SyncTradesAndStrikes/UpdateDailyPnLAndFloors.
                if (!isDailyLocked && Position.MarketPosition != MarketPosition.Flat && currentDailyTier >= 3 && currentDailyFloor > 0 && dailyRealizedPnL > currentDailyFloor)
                {
                    double allowedLossDollars = dailyRealizedPnL - currentDailyFloor;
                    double tickValue = TickSize * Instrument.MasterInstrument.PointValue;
                    double dollarsPerTickPosition = Position.Quantity * tickValue;

                    if (dollarsPerTickPosition > 0)
                    {
                        int maxLossTicks = (int)Math.Floor(allowedLossDollars / dollarsPerTickPosition);

                        if (Position.MarketPosition == MarketPosition.Long)
                        {
                            double exactFloorPrice = Instrument.MasterInstrument.RoundToTickSize(Position.AveragePrice - (maxLossTicks * TickSize));
                            if (Low[0] <= exactFloorPrice || Close[0] <= exactFloorPrice)
                            {
                                isDailyLocked = true;
                                dailyLockReason = string.Format("PISO EXACTO ALCANZADO (${0:F2})", currentDailyFloor);
                                if (!soundDailyLockPlayed)
                                {
                                    soundDailyLockPlayed = true;
                                    PlayStrategySound(SoundDailyLock);
                                }
                                Print(string.Format("****************************************************************************************\n" +
                                                    "{0} - [ESCUDO DIARIO | PISO EXACTO ALCANZADO] Precio tocó {1:F2} (Límite {2} ticks desde entrada {3:F2}).\n" +
                                                    "¡PUM, ADIÓS! Liquidando a mercado en el tick exacto para asegurar Piso de ${4:F2} USD.\n" +
                                                    "****************************************************************************************",
                                    Time[0], exactFloorPrice, maxLossTicks, Position.AveragePrice, currentDailyFloor));
                                LiquidateAllMarket("Cortacircuito_Diario_Piso_Exacto");
                                return;
                            }
                        }
                        else if (Position.MarketPosition == MarketPosition.Short)
                        {
                            double exactFloorPrice = Instrument.MasterInstrument.RoundToTickSize(Position.AveragePrice + (maxLossTicks * TickSize));
                            if (High[0] >= exactFloorPrice || Close[0] >= exactFloorPrice)
                            {
                                isDailyLocked = true;
                                dailyLockReason = string.Format("PISO EXACTO ALCANZADO (${0:F2})", currentDailyFloor);
                                if (!soundDailyLockPlayed)
                                {
                                    soundDailyLockPlayed = true;
                                    PlayStrategySound(SoundDailyLock);
                                }
                                Print(string.Format("****************************************************************************************\n" +
                                                    "{0} - [ESCUDO DIARIO | PISO EXACTO ALCANZADO] Precio tocó {1:F2} (Límite {2} ticks desde entrada {3:F2}).\n" +
                                                    "¡PUM, ADIÓS! Liquidando a mercado en el tick exacto para asegurar Piso de ${4:F2} USD.\n" +
                                                    "****************************************************************************************",
                                    Time[0], exactFloorPrice, maxLossTicks, Position.AveragePrice, currentDailyFloor));
                                LiquidateAllMarket("Cortacircuito_Diario_Piso_Exacto");
                                return;
                            }
                        }
                    }
                }

                // CORTACIRCUITO EN VIVO (v7.0): Si el PnL total (realizado + flotante) toca el piso actual
                // En Tier 3+ (Modo Dulce), el Cortacircuito en vivo actúa inmediatamente para proteger ganancias acumuladas.
                // En Tier 0 (-$650 límite inicial), Cascada y SOBB se liquidan en vivo; pero a Ratchet (3 contratos)
                // se le concede pista completa sin estrangulamiento flotante para defenderse con su SL técnico de Swing (tope 24tk).
                // Si el trade cierra por debajo del piso diario, UpdateDailyPnLAndFloors bloquea la estrategia tras el cierre.
                // En Tier 1 y 2, también se le concede pista al trade con su SL natural.
                bool evaluateLiveCortacircuito = (currentDailyTier >= 3) || (currentDailyTier == 0 && currentAce != AceType.As3_Ratchet);
                if (!isDailyLocked && evaluateLiveCortacircuito && totalDailyFloatingPnL <= currentDailyFloor)
                {
                    isDailyLocked = true;
                    dailyLockReason = string.Format("CORTACIRCUITO DIARIO ({0}) ALCANZADO (${1:F2})",
                        currentDailyTier == 0 ? "PÉRDIDA MÁXIMA" : ("PISO ESCALÓN " + currentDailyTier), currentDailyFloor);
                    
                    if (!soundDailyLockPlayed)
                    {
                        soundDailyLockPlayed = true;
                        PlayStrategySound(SoundDailyLock);
                    }

                    if (currentDailyTier == 0)
                    {
                        Print(string.Format("****************************************************************************************\n" +
                                            "{0} - [CORTACIRCUITO DE SEGURIDAD | PÉRDIDA MÁXIMA ALCANZADA]\n" +
                                            "¡APAGUE ESA VAINA! Ya perdiste el límite del día (-${1:F2} USD). Agradezca que no te hice perder más.\n" +
                                            "Olvídate de esa pérdida que fueron centavos, mañana será otro día.\n" +
                                            "¡Adiós pues, que no te veo apagando ese PC! 🛑🔒\n" +
                                            "****************************************************************************************",
                            Time[0], Math.Abs(totalDailyFloatingPnL)));
                    }
                    else
                    {
                        Print(string.Format("****************************************************************************************\n" +
                                            "{0} - [ESCUDO DIARIO | PISO DE GANANCIAS ALCANZADO]\n" +
                                            "¡APAGUE Y VÁMONOS! Te fuiste con ${1:F2} USD en el bolsillo, ¡vete a montar cicla! 🚴‍♂️💨\n" +
                                            "¿Qué haces pegado a ese PC todo el día si ya ganaste? ¡Para qué más!\n" +
                                            "Liquidando a mercado inmediatamente. Operativa bloqueada por hoy con la plata a salvo.\n" +
                                            "****************************************************************************************",
                            Time[0], totalDailyFloatingPnL));
                    }
                    
                    if (Position.MarketPosition != MarketPosition.Flat)
                        LiquidateAllMarket("Cortacircuito_Diario_Piso");
                    return;
                }
            }

            // 6. GESTIÓN DE SALIDAS DINÁMICAS Y ESCALONAMIENTO
            // REGLA DE ORO INSTITUCIONAL: Mientras haya posición abierta en mercado, las salidas dinámicas SIEMPRE se gestionan para proteger el capital
            if (Position.MarketPosition != MarketPosition.Flat)
            {
                ManageDynamicExits();
            }

            // Si la estrategia ya está bloqueada por el día (Cortacircuito / Victoria Temprana), no evalúa nuevas entradas
            if (isDailyLocked) return;

            // 7. EVALUACIÓN DE ENTRADAS DE LOS 4 ASES (SOLO SI BOTÓN ACTIVO, FLAT Y EN HORARIO VÁLIDO)
            if (isStrategyActive && Position.MarketPosition == MarketPosition.Flat && isTradingTime && !isDailyLocked)
            {
                // Reseteo estructural estricto del ciclo de Cascada (SOLO cuando el precio descansa físicamente en la Línea Media)
                if ((cascadaCycleLongFired || cascadaSecondChanceLongAvailable || cascadaSecondChanceLongUsed || cascadaClimaxUpperReached) && Low[0] <= keltnerBig.Midline[0])
                {
                    cascadaCycleLongFired = false;
                    cascadaSecondChanceLongAvailable = false;
                    cascadaSecondChanceLongUsed = false;
                    cascadaClimaxUpperReached = false;
                }
                if ((cascadaCycleShortFired || cascadaSecondChanceShortAvailable || cascadaSecondChanceShortUsed || cascadaClimaxLowerReached) && High[0] >= keltnerBig.Midline[0])
                {
                    cascadaCycleShortFired = false;
                    cascadaSecondChanceShortAvailable = false;
                    cascadaSecondChanceShortUsed = false;
                    cascadaClimaxLowerReached = false;
                }

                // GESTIÓN DE RIESGO INTELIGENTE: Verificamos si existe margen para operar al menos 1 contrato con Stop saludable
                if (GetRiskAdjustedContracts() <= 0)
                {
                    // No hay margen suficiente ni para 1 contrato sin arriesgar el piso; protegemos el capital
                    return;
                }

                // AS 1 y AS 2: Desactivados permanentemente en v12.0 tras auditoría histórica cuantitativa
                // EvaluateAs1_Zona1();
                // EvaluateAs2_SOBB();

                // AS 3: Ratchet (Chicle Parabólico Vertical Institucional - Bidireccional v4.0)
                if (Position.MarketPosition == MarketPosition.Flat)
                {
                    EvaluateAs3_Ratchet_Long();
                    if (Position.MarketPosition == MarketPosition.Flat)
                        EvaluateAs3_Ratchet_Short();
                }

                // AS 4: Cascada (Cazador de Rápidos de Río con Filtro de Persistencia de Pendiente 2b)
                if (Position.MarketPosition == MarketPosition.Flat)
                    EvaluateAs4_Cascada50();

                // AS 5: Extremo a Extremo (PROPUESTA-C7: Swing afuera Banda 3.5 -> Banda 3.5 opuesta, 1 contrato)
                if (Position.MarketPosition == MarketPosition.Flat)
                    EvaluateAs5_ExtremoExtremo();
            }
        }
        #endregion

        #region Actualización de Contadores de Mercado
        private void UpdateMarketCounters()
        {
            int timeNow = ToTime(Time[0]);

            // Inicialización de seguridad para lastTemaSide en la primera barra válida
            if (lastTemaSide == 0)
            {
                lastTemaSide = (tema9[1] <= ema200[1]) ? -1 : 1;
            }

            // === CONTADOR AS 1: ZONA 1 (GOLAZO SINCRONIZADO: ACUMULACIÓN 100 BARRAS + CRONÓMETRO 40 BARRAS) ===
            double currentUpTicks   = (tema9[0] - ema200[0]) / TickSize;
            double currentDownTicks = (ema200[0] - tema9[0]) / TickSize;

            double upperBig   = keltnerBig.Upper[0];
            double lowerBig   = keltnerBig.Lower[0];
            double upperSmall = keltnerSmall.Upper[0];
            double lowerSmall = keltnerSmall.Lower[0];
            double midline    = keltnerBig.Midline[0];

            // =========================================================================
            // A) MONITOREO DE ACUMULACIÓN Y CRONÓMETRO 40 BARRAS PARA LARGOS
            // =========================================================================
            // 1. Acumulación de 100 barras: La línea azul (TEMA 9) por debajo de la línea roja (EMA 200) sin cruzar
            // La referencia pura es la TEMA 9 contra la EMA 200 (sin asfixia por mechas o ruido del precio).
            bool temaBajoEma = tema9[0] < ema200[0];

            if (temaBajoEma && !z1WaitingForMidlineLong)
            {
                barsBelowEmaWithoutCross++;
                if (barsBelowEmaWithoutCross >= MinBarsZona1)
                {
                    z1LongArmed = true;
                }
                // Acumulación silenciosa (Z1 inactivo en v12.0)
                // if (timeNow >= StartTime && timeNow <= ForceCloseTime && barsBelowEmaWithoutCross % 25 == 0)
                //     Print(string.Format("{0} - [PAS - Z1-100B | LARGO ACUMULANDO] TEMA9 < EMA200 por {1}/{2} barras | Armed: {3}", Time[0], barsBelowEmaWithoutCross, MinBarsZona1, z1LongArmed));
            }
            else if (!z1WaitingForMidlineLong)
            {
                if (!z1LongArmed)
                {
                    barsBelowEmaWithoutCross = 0;
                }
            }

            // 2. Activación del Cronómetro de 40 Barras:
            // Al darse el cruce alcista (TEMA 9 cruza hacia arriba de EMA 200) tras haber acumular >= 100 barras
            if (z1LongArmed && !z1WaitingForMidlineLong && tema9[0] > ema200[0])
            {
                z1WaitingForMidlineLong = true;
                z1MidlineCountdownLong = 0;
                z1LongArmed = false;
                barsBelowEmaWithoutCross = 0;
            }

            // 3. Monitoreo durante las 40 Barras de Largo:
            if (z1WaitingForMidlineLong)
            {
                z1MidlineCountdownLong++;

                // A) Si supera la ventana máxima de 40 barras: expira
                if (z1MidlineCountdownLong > Z1MaxBarsToMidline)
                {
                    z1WaitingForMidlineLong = false;
                    z1MidlineCountdownLong = 0;
                }
                // B) Si la TEMA 9 hace un gancho falso real y penetra por debajo de la EMA 200 por >= 1 tick (0.25 pts):
                else if ((ema200[0] - tema9[0]) >= (1.0 * TickSize))
                {
                    z1WaitingForMidlineLong = false;
                    z1MidlineCountdownLong = 0;
                }
            }

            // =========================================================================
            // B) MONITOREO DE ACUMULACIÓN Y CRONÓMETRO 40 BARRAS PARA CORTOS
            // =========================================================================
            // 1. Acumulación de 100 barras: La línea azul (TEMA 9) por encima de la línea roja (EMA 200) sin cruzar
            bool temaSobreEma = tema9[0] > ema200[0];

            if (temaSobreEma && !z1WaitingForMidlineShort)
            {
                barsAboveEmaWithoutCross++;
                if (barsAboveEmaWithoutCross >= MinBarsZona1)
                {
                    z1ShortArmed = true;
                }
            }
            else if (!z1WaitingForMidlineShort)
            {
                if (!z1ShortArmed)
                {
                    barsAboveEmaWithoutCross = 0;
                }
            }

            // 2. Activación del Cronómetro de 40 Barras para Cortos:
            if (z1ShortArmed && !z1WaitingForMidlineShort && tema9[0] < ema200[0])
            {
                z1WaitingForMidlineShort = true;
                z1MidlineCountdownShort = 0;
                z1ShortArmed = false;
                barsAboveEmaWithoutCross = 0;
            }

            // 3. Monitoreo durante las 40 Barras de Corto:
            if (z1WaitingForMidlineShort)
            {
                z1MidlineCountdownShort++;

                if (z1MidlineCountdownShort > Z1MaxBarsToMidline)
                {
                    z1WaitingForMidlineShort = false;
                    z1MidlineCountdownShort = 0;
                }
                // B) Si la TEMA 9 hace un gancho falso real y penetra por encima de la EMA 200 por >= 1 tick (0.25 pts):
                else if ((tema9[0] - ema200[0]) >= (1.0 * TickSize))
                {
                    z1WaitingForMidlineShort = false;
                    z1MidlineCountdownShort = 0;
                }
            }

            // Rastrear estado de cruces de TEMA respecto a EMA200 (Fiel a SniperSurfer)
            if (timeNow < StartTime)
            {
                if (tema9[0] > ema200[0]) lastTemaSide = 1;
                else if (tema9[0] < ema200[0]) lastTemaSide = -1;
            }
            else
            {
                if (tema9[0] <= ema200[0])
                {
                    crossUpConsumed = false;
                    if (crossDownConsumed) lastTemaSide = -1;
                }
                if (tema9[0] >= ema200[0])
                {
                    crossDownConsumed = false;
                    if (crossUpConsumed) lastTemaSide = 1;
                }
            }

            // === CONTADOR AS 4: CASCADA (Separación de EMA 200 > 4 ticks de Banda 3.5 - Silencioso) ===
            double separationDist = 4 * TickSize;

            // Bajista (EMA 200 arriba de Upper 3.5 por > 4 ticks)
            if (ema200[0] > (keltnerBig.Upper[0] + separationDist))
            {
                barsCascadaShortCount++;
            }
            else
            {
                barsCascadaShortCount = 0;
            }

            // Alcista (EMA 200 abajo de Lower 3.5 por > 4 ticks)
            if (ema200[0] < (keltnerBig.Lower[0] - separationDist))
            {
                barsCascadaLongCount++;
            }
            else
            {
                barsCascadaLongCount = 0;
            }

            // === CONTADOR DE PERSISTENCIA DE PENDIENTE NORMALIZADA PARA CASCADA (v12.0) ===
            // Requiere que la aceleración institucional se sostenga al menos 2 barras consecutivas
            // para evitar falsas rupturas en agotamientos o micro-amagues efímeros.
            double currentMidSlope = GetNormalizedSlope(keltnerBig.Midline);
            if (currentMidSlope >= CascadaSlopeThreshold)
                cascadaConsecutiveSlopeBarsLong++;
            else
                cascadaConsecutiveSlopeBarsLong = 0;

            if (currentMidSlope <= -CascadaSlopeThreshold)
                cascadaConsecutiveSlopeBarsShort++;
            else
                cascadaConsecutiveSlopeBarsShort = 0;
        }
        #endregion

        #region Cálculo de Pendiente Normalizada Institucional (LinReg 5 Barras / ATR 14)
        /// <summary>
        /// Calcula la pendiente de regresión lineal por mínimos cuadrados (OLS) sobre 5 barras
        /// y la normaliza dividiéndola por el ATR(14), obteniendo un ratio adimensional de aceleración/inclinación.
        /// Fórmula cerrada OLS 5 barras: m = (2*Y[0] + 1*Y[1] - 1*Y[3] - 2*Y[4]) / 10
        /// Pendiente Normalizada = m / ATR(14)
        /// </summary>
        private double GetNormalizedSlope(ISeries<double> series)
        {
            if (CurrentBar < 15 || atr14 == null) return 0.0;
            
            double atr = atr14[0];
            if (atr <= 0.0001) return 0.0;

            // Regresión lineal exacta de 5 barras (pesos centrados: x in {-2, -1, 0, 1, 2})
            double linRegSlope = ((2.0 * series[0]) + (1.0 * series[1]) - (1.0 * series[3]) - (2.0 * series[4])) / 10.0;

            // Normalización por volatilidad
            return linRegSlope / atr;
        }
        #endregion

        #region Módulos de Entrada de los 4 Ases

        // =========================================================================
        // AS 1: FRANCOTIRADOR ZONA 1 (GOLAZO SINCRONIZADO: EMA200 A LÍNEA MEDIA EN 40 BARRAS)
        // =========================================================================
        private void EvaluateAs1_Zona1()
        {
            double upperSmall   = keltnerSmall.Upper[0];
            double lowerSmall   = keltnerSmall.Lower[0];
            double upperBig     = keltnerBig.Upper[0];
            double lowerBig     = keltnerBig.Lower[0];
            double midline      = keltnerBig.Midline[0];
            double normSlope    = GetNormalizedSlope(keltnerBig.Midline);

            // =========================================================================
            // AS 1 - GOLAZO LARGO: Toque de Línea Media durante ventana de 40 barras
            // =========================================================================
            if (z1WaitingForMidlineLong)
            {
                // 1. Toque o cruce de EMA 200 a la Línea Media:
                // La EMA 200 venía descendiendo y ahora toca o cruza la Línea Media
                bool emaTocoMidline = (ema200[0] <= midline) || (Math.Abs(ema200[0] - midline) <= (1.0 * TickSize));

                if (emaTocoMidline)
                {
                    // 2. Pendiente Normalizada positiva de la Línea Media (m/ATR >= Zona1SlopeThreshold)
                    bool pendienteMidlineAlcista = normSlope >= Zona1SlopeThreshold;

                    // 3. Ubicación del precio: Zona 1 o Zona 0 moderada (no más de 10 ticks sobre Upper 3.5)
                    bool precioEnZona = (Close[0] >= upperSmall) && (Close[0] <= upperBig + (Z1MaxZone0Ticks * TickSize));

                    // 4. Confirmación de TEMA 9 (azul) sin gancho falso bajo EMA 200 (tolerancia 1 tick)
                    bool confirmacionAlcista = (ema200[0] - tema9[0]) < (1.0 * TickSize);

                    if (pendienteMidlineAlcista && precioEnZona && confirmacionAlcista)
                    {
                        ExecuteAceEntry(AceType.As1_Zona1_100Bar, MarketPosition.Long, "Z1-100Bar_Long");
                        Print(string.Format("{0} - [PAS - Z1-100Bar v10.2 | ¡GOLAZO LARGO EJECUTADO!] Entrada @ ~{1:F2} en barra {2}/40 | Pendiente Normalizada: +{3:F2} (Mínimo Z1: +{4:F2}) | ATR: {5:F2} pts | TEMA9 ({6:F2}) > EMA200 ({7:F2})",
                            Time[0], Close[0], z1MidlineCountdownLong, normSlope, Zona1SlopeThreshold, atr14 != null ? atr14[0] : 0.0, tema9[0], ema200[0]));
                    }
                    else
                    {
                        Print(string.Format("{0} - [PAS - Z1-100B v10.2 | ¡PAILAS MI PEZ!] Cruce Midline en barra {1}/40 descartado: Pendiente en +{2:F2} (Requerido Z1: >={3:F2}, ZonaOK: {4}, ConfOK: {5}) | ATR: {6:F2} pts. ¡Mercado plano sin fuerza, no regalamos ni un dólar!",
                            Time[0], z1MidlineCountdownLong, normSlope, Zona1SlopeThreshold, precioEnZona, confirmacionAlcista, atr14 != null ? atr14[0] : 0.0));
                    }

                    // REGLA DE ORO DE PRECISIÓN: El cruce ya ocurrió. Se resetea inmediatamente el cronómetro
                    // tanto si disparó como si se descartó, eliminando cualquier posibilidad de entradas tardías.
                    z1WaitingForMidlineLong = false;
                    z1MidlineCountdownLong = 0;
                    return;
                }
            }

            // =========================================================================
            // AS 1 - GOLAZO CORTO: Toque de Línea Media durante ventana de 40 barras
            // =========================================================================
            if (z1WaitingForMidlineShort)
            {
                // 1. Toque o cruce de EMA 200 a la Línea Media:
                // La EMA 200 venía ascendiendo y ahora toca o cruza la Línea Media
                bool emaTocoMidline = (ema200[0] >= midline) || (Math.Abs(ema200[0] - midline) <= (1.0 * TickSize));

                if (emaTocoMidline)
                {
                    // 2. Pendiente Normalizada negativa de la Línea Media (m/ATR <= -Zona1SlopeThreshold)
                    bool pendienteMidlineBajista = normSlope <= -Zona1SlopeThreshold;

                    // 3. Ubicación del precio: Zona 4 o Zona 5 moderada (no más de 10 ticks bajo Lower 3.5)
                    bool precioEnZona = (Close[0] <= lowerSmall) && (Close[0] >= lowerBig - (Z1MaxZone0Ticks * TickSize));

                    // 4. Confirmación de TEMA 9 (azul) sin gancho falso sobre EMA 200 (tolerancia 1 tick)
                    bool confirmacionBajista = (tema9[0] - ema200[0]) < (1.0 * TickSize);

                    if (pendienteMidlineBajista && precioEnZona && confirmacionBajista)
                    {
                        ExecuteAceEntry(AceType.As1_Zona1_100Bar, MarketPosition.Short, "Z1-100Bar_Short");
                        Print(string.Format("{0} - [PAS - Z1-100Bar v10.2 | ¡GOLAZO CORTO EJECUTADO!] Entrada @ ~{1:F2} en barra {2}/40 | Pendiente Normalizada: {3:F2} (Mínimo Z1: -{4:F2}) | ATR: {5:F2} pts | TEMA9 ({6:F2}) < EMA200 ({7:F2})",
                            Time[0], Close[0], z1MidlineCountdownShort, normSlope, Zona1SlopeThreshold, atr14 != null ? atr14[0] : 0.0, tema9[0], ema200[0]));
                    }
                    else
                    {
                        Print(string.Format("{0} - [PAS - Z1-100B v10.2 | ¡PAILAS MI PEZ!] Cruce Midline en barra {1}/40 descartado: Pendiente en {2:F2} (Requerido Z1: <={3:F2}, ZonaOK: {4}, ConfOK: {5}) | ATR: {6:F2} pts. ¡Mercado plano sin fuerza, no regalamos ni un dólar!",
                            Time[0], z1MidlineCountdownShort, normSlope, -Zona1SlopeThreshold, precioEnZona, confirmacionBajista, atr14 != null ? atr14[0] : 0.0));
                    }

                    // REGLA DE ORO DE PRECISIÓN: El cruce ya ocurrió. Se resetea inmediatamente el cronómetro
                    // tanto si disparó como si se descartó, eliminando cualquier posibilidad de entradas tardías.
                    z1WaitingForMidlineShort = false;
                    z1MidlineCountdownShort = 0;
                    return;
                }
            }
        }

        // =========================================================================
        // AS 2: SOBB (SurferOutBigBanda - FILTRO DE 2 CAPAS: EMA ZONA 3 Y PENDIENTE NORMALIZADA)
        // =========================================================================
        private void EvaluateAs2_SOBB()
        {
            double upperBig   = keltnerBig.Upper[0];
            double lowerBig   = keltnerBig.Lower[0];
            double midline    = keltnerBig.Midline[0];
            double upperSmall = keltnerSmall.Upper[0];
            double lowerSmall = keltnerSmall.Lower[0];

            double normMidSlope   = GetNormalizedSlope(keltnerBig.Midline);
            double normUpperSlope = GetNormalizedSlope(keltnerBig.Upper);
            double normLowerSlope = GetNormalizedSlope(keltnerBig.Lower);

            // =========================================================================
            // SOBB LARGO: Cruce de TEMA 9 hacia afuera + Confirmación de Barras Consecutivas (v9.0)
            // 1. Armado: TEMA 9 cruza por primera vez hacia afuera de Upper 3.5.
            // 2. Desarmado por repliegue: Si TEMA 9 regresa adentro (<= Upper 3.5), se desactiva.
            // 3. Conteo de Barras Flotando Afuera (Low > Upper 3.5):
            //    - Barra 1 Afuera: Inicializa contador = 1.
            //    - Barra 2 Afuera: Si High[0] > High[1] (rompe techo anterior y continúa el empuje alcista)
            //      y se cumplen las 2 capas (EMA en Zona 3 + Pendientes Normalizadas alineadas >= SobbSlopeThreshold) -> ¡DISPARO LARGO!
            //    - Si High[0] <= High[1] (vela frenada/pequeña): Espera a la Barra 3 afuera.
            //    - Barra 3 Afuera: Si High[0] > High[1] y capas OK -> ¡DISPARO LARGO!
            //    - Si se pasa de SobbMaxFloatingBarsWindow (3 barras) sin romper techo o si regresa adentro -> ¡PAILAS!
            // =========================================================================
            bool isTemaCruzoSalidaLargo = (tema9[1] <= keltnerBig.Upper[1] && tema9[0] > upperBig);
            if (isTemaCruzoSalidaLargo)
            {
                sobbArmedLong = true;
                sobbHasFloatedLong = false;
                sobbFloatingBarsCountLong = 0;
                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - LARGO ARMADO] TEMA 9 ({1:F2}) cruzó hacia afuera de Upper 3.5 ({2:F2}). Espera de {3} barras consecutivas afuera con rompimiento alcista.",
                    Time[0], tema9[0], upperBig, SobbRequiredFloatingBars));
            }
            else if (tema9[0] <= upperBig)
            {
                if (sobbArmedLong)
                {
                    sobbArmedLong = false;
                    sobbHasFloatedLong = false;
                    sobbFloatingBarsCountLong = 0;
                    Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - LARGO DESARMADO] TEMA 9 ({1:F2}) regresó dentro del canal sin haber disparado. Espera cancelada.",
                        Time[0], tema9[0]));
                }
            }

            if (sobbArmedLong)
            {
                bool isVelaFlotandoLargo = (Low[0] > upperBig);
                if (isVelaFlotandoLargo)
                {
                    sobbHasFloatedLong = true;
                    sobbFloatingBarsCountLong++;

                    bool isEmaZonaLargo    = (ema200[0] <= midline && ema200[0] >= lowerSmall);
                    bool isPendientesLargo = (normMidSlope >= SobbSlopeThreshold && normUpperSlope >= SobbSlopeThreshold);

                    // CAPA 1: EMA 200 en Zona 3 (Contexto Macro Estricto e Inmediato)
                    if (!isEmaZonaLargo)
                    {
                        sobbArmedLong = false;
                        sobbHasFloatedLong = false;
                        sobbFloatingBarsCountLong = 0;
                        Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - ¡PAILAS MI PEZ!] Largo descartado: Vela flotando #{1} afuera pero EMA 200 ({2:F2}) fuera de Zona 3 ([{3:F2}, {4:F2}]). ¡Apague y vámonos!",
                            Time[0], sobbFloatingBarsCountLong, ema200[0], lowerSmall, midline));
                    }
                    // REGLA DE ORO v9.0: Evaluación de Barras Consecutivas y Rompimiento de Techo (Higher High)
                    else if (sobbFloatingBarsCountLong >= SobbRequiredFloatingBars && sobbFloatingBarsCountLong <= SobbMaxFloatingBarsWindow)
                    {
                        // Si la barra actual supera el techo de la barra anterior (empuje alcista activo)
                        bool rompioTechoAnterior = (High[0] > High[1]);

                        if (rompioTechoAnterior && isPendientesLargo)
                        {
                            // ¡Confirmación estructural completa de 2 o 3 barras consecutivas con pendiente institucional!
                            sobbArmedLong = false;
                            sobbHasFloatedLong = false;
                            sobbFloatingBarsCountLong = 0;
                            ExecuteAceEntry(AceType.As2_SOBB, MarketPosition.Long, "SOBB_Long");
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - ¡PUM, ADIÓS! QUÉ GROSERÍA DE TRADE] ¡Largo disparado @ ~{1:F2}! {2} barras consecutivas afuera con High ({3:F2}) > High[1] ({4:F2}) | Pendiente Mid: +{5:F2}, Upper: +{6:F2} (Mínimo SOBB: +{7:F2}) | ATR: {8:F2} pts.",
                                Time[0], Close[0], sobbFloatingBarsCountLong, High[0], High[1], normMidSlope, normUpperSlope, SobbSlopeThreshold, atr14 != null ? atr14[0] : 0.0));
                            return;
                        }
                        else if (!rompioTechoAnterior)
                        {
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - LARGO FRENADO] Barra #{1} afuera pero techo High ({2:F2}) no superó High[1] ({3:F2}). Esperando impulso en siguiente barra...",
                                Time[0], sobbFloatingBarsCountLong, High[0], High[1]));
                        }
                        else
                        {
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - ¡PAILAS MI PEZ!] Largo en espera de pendiente: Midline en +{1:F2}, Upper en +{2:F2} vs Umbral SOBB requerido: +{3:F2} | ATR: {4:F2} pts. Mercado plano/ruido, ¡no arriesgamos!",
                                Time[0], normMidSlope, normUpperSlope, SobbSlopeThreshold, atr14 != null ? atr14[0] : 0.0));
                        }
                    }
                    else if (sobbFloatingBarsCountLong > SobbMaxFloatingBarsWindow)
                    {
                        // Superó la ventana de 3 barras consecutivas sin confirmar rompimiento
                        sobbArmedLong = false;
                        sobbHasFloatedLong = false;
                        sobbFloatingBarsCountLong = 0;
                        Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - ¡PAILAS!] Pasaron {1} barras afuera sin rompimiento alcista con pendiente. Setup cancelado.",
                            Time[0], SobbMaxFloatingBarsWindow));
                    }
                    else
                    {
                        // Barra 1 afuera: guardando posición y esperando barra 2
                        Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - BARRA 1 AFUERA] Primera vela 100% afuera (Low {1:F2} > Upper {2:F2}). Esperando Barra 2 consecutiva...",
                            Time[0], Low[0], upperBig));
                    }
                }
                else
                {
                    // La vela ya no está 100% afuera (se metió adentro o tocó la banda) -> ¡PAILAS!
                    if (sobbHasFloatedLong || sobbFloatingBarsCountLong > 0)
                    {
                        sobbArmedLong = false;
                        sobbHasFloatedLong = false;
                        sobbFloatingBarsCountLong = 0;
                        Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - LARGO DESARMADO POR REPLIEGUE] El precio regresó adentro de Upper 3.5 ({1:F2}) tras {2} barra(s) afuera. ¡Pailas! Setup cancelado.",
                            Time[0], upperBig, sobbFloatingBarsCountLong));
                    }
                }
            }

            // =========================================================================
            // SOBB CORTO: Cruce de TEMA 9 hacia afuera + Confirmación de Barras Consecutivas (v9.0)
            // 1. Armado: TEMA 9 cruza por primera vez hacia afuera de Lower 3.5.
            // 2. Desarmado por repliegue: Si TEMA 9 regresa adentro (>= Lower 3.5), se desactiva.
            // 3. Conteo de Barras Flotando Afuera (High < Lower 3.5):
            //    - Barra 1 Afuera: Inicializa contador = 1.
            //    - Barra 2 Afuera: Si Low[0] < Low[1] (rompe piso anterior y continúa el empuje bajista)
            //      y se cumplen las 2 capas (EMA en Zona 3 + Pendientes Normalizadas alineadas <= -SobbSlopeThreshold) -> ¡DISPARO CORTO!
            //    - Si Low[0] >= Low[1] (vela frenada/pequeña): Espera a la Barra 3 afuera.
            //    - Barra 3 Afuera: Si Low[0] < Low[1] y capas OK -> ¡DISPARO CORTO!
            //    - Si se pasa de SobbMaxFloatingBarsWindow (3 barras) sin romper piso o si regresa adentro -> ¡PAILAS!
            // =========================================================================
            bool isTemaCruzoSalidaCorto = (tema9[1] >= keltnerBig.Lower[1] && tema9[0] < lowerBig);
            if (isTemaCruzoSalidaCorto)
            {
                sobbArmedShort = true;
                sobbHasFloatedShort = false;
                sobbFloatingBarsCountShort = 0;
                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - CORTO ARMADO] TEMA 9 ({1:F2}) cruzó hacia afuera de Lower 3.5 ({2:F2}). Espera de {3} barras consecutivas afuera con rompimiento bajista.",
                    Time[0], tema9[0], lowerBig, SobbRequiredFloatingBars));
            }
            else if (tema9[0] >= lowerBig)
            {
                if (sobbArmedShort)
                {
                    sobbArmedShort = false;
                    sobbHasFloatedShort = false;
                    sobbFloatingBarsCountShort = 0;
                    Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - CORTO DESARMADO] TEMA 9 ({1:F2}) regresó dentro del canal sin haber disparado. Espera cancelada.",
                        Time[0], tema9[0]));
                }
            }

            if (sobbArmedShort)
            {
                bool isVelaFlotandoCorto = (High[0] < lowerBig);
                if (isVelaFlotandoCorto)
                {
                    sobbHasFloatedShort = true;
                    sobbFloatingBarsCountShort++;

                    bool isEmaZonaCorto    = (ema200[0] >= midline && ema200[0] <= upperSmall);
                    bool isPendientesCorto = (normMidSlope <= -SobbSlopeThreshold && normLowerSlope <= -SobbSlopeThreshold);

                    // CAPA 1: EMA 200 en Zona 3 (Contexto Macro Estricto e Inmediato)
                    if (!isEmaZonaCorto)
                    {
                        sobbArmedShort = false;
                        sobbHasFloatedShort = false;
                        sobbFloatingBarsCountShort = 0;
                        Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - ¡PAILAS MI PEZ!] Corto descartado: Vela flotando #{1} afuera pero EMA 200 ({2:F2}) fuera de Zona 3 ([{3:F2}, {4:F2}]). ¡Apague y vámonos!",
                            Time[0], sobbFloatingBarsCountShort, ema200[0], midline, upperSmall));
                    }
                    // REGLA DE ORO v9.0: Evaluación de Barras Consecutivas y Rompimiento de Suelo (Lower Low)
                    else if (sobbFloatingBarsCountShort >= SobbRequiredFloatingBars && sobbFloatingBarsCountShort <= SobbMaxFloatingBarsWindow)
                    {
                        // Si la barra actual perfora el suelo de la barra anterior (empuje bajista activo)
                        bool rompioSueloAnterior = (Low[0] < Low[1]);

                        if (rompioSueloAnterior && isPendientesCorto)
                        {
                            // ¡Confirmación estructural completa de 2 o 3 barras consecutivas con pendiente institucional!
                            sobbArmedShort = false;
                            sobbHasFloatedShort = false;
                            sobbFloatingBarsCountShort = 0;
                            ExecuteAceEntry(AceType.As2_SOBB, MarketPosition.Short, "SOBB_Short");
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - ¡PUM, ADIÓS! QUÉ GROSERÍA DE TRADE] ¡Corto disparado @ ~{1:F2}! {2} barras consecutivas afuera con Low ({3:F2}) < Low[1] ({4:F2}) | Pendiente Mid: {5:F2}, Lower: {6:F2} (Mínimo SOBB: -{7:F2}) | ATR: {8:F2} pts.",
                                Time[0], Close[0], sobbFloatingBarsCountShort, Low[0], Low[1], normMidSlope, normLowerSlope, SobbSlopeThreshold, atr14 != null ? atr14[0] : 0.0));
                            return;
                        }
                        else if (!rompioSueloAnterior)
                        {
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - CORTO FRENADO] Barra #{1} afuera pero suelo Low ({2:F2}) no perforó Low[1] ({3:F2}). Esperando impulso en siguiente barra...",
                                Time[0], sobbFloatingBarsCountShort, Low[0], Low[1]));
                        }
                        else
                        {
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - ¡PAILAS MI PEZ!] Corto en espera de pendiente: Midline en {1:F2}, Lower en {2:F2} vs Umbral SOBB requerido: -{3:F2} | ATR: {4:F2} pts. Mercado plano/ruido, ¡no arriesgamos!",
                                Time[0], normMidSlope, normLowerSlope, SobbSlopeThreshold, atr14 != null ? atr14[0] : 0.0));
                        }
                    }
                    else if (sobbFloatingBarsCountShort > SobbMaxFloatingBarsWindow)
                    {
                        // Superó la ventana de 3 barras consecutivas sin confirmar rompimiento
                        sobbArmedShort = false;
                        sobbHasFloatedShort = false;
                        sobbFloatingBarsCountShort = 0;
                        Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - ¡PAILAS!] Pasaron {1} barras afuera sin rompimiento bajista con pendiente. Setup cancelado.",
                            Time[0], SobbMaxFloatingBarsWindow));
                    }
                    else
                    {
                        // Barra 1 afuera: guardando posición y esperando barra 2
                        Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - BARRA 1 AFUERA] Primera vela 100% afuera (High {1:F2} < Lower {2:F2}). Esperando Barra 2 consecutiva...",
                            Time[0], High[0], lowerBig));
                    }
                }
                else
                {
                    // La vela ya no está 100% afuera (se metió adentro o tocó la banda) -> ¡PAILAS!
                    if (sobbHasFloatedShort || sobbFloatingBarsCountShort > 0)
                    {
                        sobbArmedShort = false;
                        sobbHasFloatedShort = false;
                        sobbFloatingBarsCountShort = 0;
                        Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - CORTO DESARMADO POR REPLIEGUE] El precio regresó adentro de Lower 3.5 ({1:F2}) tras {2} barra(s) afuera. ¡Pailas! Setup cancelado.",
                            Time[0], lowerBig, sobbFloatingBarsCountShort));
                    }
                }
            }
        }

        // =========================================================================
        // AS 3: RATCHET v7.0 (SWING SURFER DE EXPANSIÓN ESTRUCTURAL - LARGOS)
        /// <summary>
        /// Verifica la regla de confirmación de color de velas configurada para Ratchet v9.1.
        /// </summary>
        private bool PassesRatchetCandleRule(bool isLong, int strength, bool isDelayedBar5)
        {
            switch (RatchetCandleConfirmMode)
            {
                case RatchetCandleConfirmModeEnum.Last2Candles_V3V4:
                    return AreRecentCandlesInDirection(isLong, 2);
                case RatchetCandleConfirmModeEnum.Last3Candles_V2V3V4:
                    return AreRecentCandlesInDirection(isLong, 3);
                case RatchetCandleConfirmModeEnum.All4Candles_V1toV4:
                    return AreRecentCandlesInDirection(isLong, Math.Max(1, strength));
                case RatchetCandleConfirmModeEnum.WaitBar5_V4V5:
                    // Al pre-armar en V4 exige V4 [0] a favor; al disparar en V5 exige V4 [1] y V5 [0] a favor
                    return AreRecentCandlesInDirection(isLong, isDelayedBar5 ? 2 : 1);
                default:
                    return true;
            }
        }

        private bool AreRecentCandlesInDirection(bool isLong, int candleCount)
        {
            if (CurrentBar < candleCount) return false;
            for (int i = 0; i < candleCount; i++)
            {
                if (isLong ? (Close[i] <= Open[i]) : (Close[i] >= Open[i]))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Valida Zona respecto a Línea Blanca (Midline), bloqueo de choque pegado a Midline (#midline-cerca)
        /// y pista mínima libre hasta Banda Grande 3.5 para Ratchet v9.1.
        /// </summary>
        private bool ValidateRatchetZoneAndRunway(bool isLong, out int startingZone, out string rejectReason)
        {
            startingZone = 0;
            rejectReason = string.Empty;

            double midline = keltnerBig.Midline[0];
            double band175 = isLong ? keltnerSmall.Upper[0] : keltnerSmall.Lower[0];
            double band35  = isLong ? keltnerBig.Upper[0]   : keltnerBig.Lower[0];

            bool isPastMidline = isLong ? (Close[0] > midline) : (Close[0] < midline);
            bool isPastBand175 = isLong ? (Close[0] > band175) : (Close[0] < band175);

            // 1. Bloqueo de choque pegado antes de cruzar Midline (#midline-cerca)
            if (RatchetMinPreMidlineTicks > 0.0 && !isPastMidline)
            {
                double distToMidlineTicks = (isLong ? (midline - Close[0]) : (Close[0] - midline)) / TickSize;
                if (distToMidlineTicks <= RatchetMinPreMidlineTicks)
                {
                    rejectReason = string.Format("Pegado antes de Midline ({0:F1}tk <= {1:F1}tk mín requeridos — filtro #midline-cerca).",
                        distToMidlineTicks, RatchetMinPreMidlineTicks);
                    return false;
                }
            }

            // 2. Permiso de Línea Blanca / Zona Media
            if (RatchetAllowMiddleZone)
            {
                // Permite Zona 0 y Zona 1 (hasta Banda 1.75); prohíbe perseguir más allá de Banda 1.75
                if (isPastBand175)
                {
                    rejectReason = string.Format("Superó Banda Azul 1.75 ({0:F2} vs {1:F2}). Zona Media permitida solo hasta Banda 1.75.", Close[0], band175);
                    return false;
                }
            }
            else if (RatchetRequireOriginZoneOnly && isPastMidline)
            {
                double ticksOver = Math.Abs(Close[0] - midline) / TickSize;
                rejectReason = string.Format("Cerró en {0:F2} ({1:F1}tk más allá de Línea Media {2:F2}). Solo descuento/sobreprecio activo.",
                    Close[0], ticksOver, midline);
                return false;
            }

            // 3. Pista mínima libre restante hacia Banda Grande 3.5 (solo útil si exige espacio para C1/C2)
            if (RatchetMinRoomToBand35Ticks > 0.0)
            {
                double roomTicks = (isLong ? (band35 - Close[0]) : (Close[0] - band35)) / TickSize;
                if (roomTicks < RatchetMinRoomToBand35Ticks)
                {
                    rejectReason = string.Format("Pista libre insuficiente hasta Banda 3.5 ({0:F1}tk < {1:F1}tk mín requeridos).",
                        roomTicks, RatchetMinRoomToBand35Ticks);
                    return false;
                }
            }

            startingZone = isPastBand175 ? 2 : (isPastMidline ? 1 : 0);
            return true;
        }

        // =========================================================================
        // AS 3: RATCHET v9.1 (SWING SURFER DE EXPANSIÓN ESTRUCTURAL - LARGOS)
        // =========================================================================
        private void EvaluateAs3_Ratchet_Long()
        {
            if (!RatchetEnabled) return;

            // 0. CANDADO DE ENFRIAMIENTO POST-STOP / ABORTO PREMATURO (v7.0):
            // Cuarentena estricta obligatoria tras Stop Loss o Aborto Prematuro. Evita ametrallamiento.
            if (CurrentBar < ratchetLongCooldownUntilBar)
            {
                ratchetWait5LongArmed = false;
                return;
            }

            // Requerimos suficientes barras para evaluar el swing
            int strength = Math.Max(1, RatchetSwingStrength);
            if (CurrentBar < (strength * 2) + 5) return;

            bool isDelayedBar5 = false;
            int swingBarAgo = -1;
            int absoluteSwingBar = -1;
            double swingLowPrice = 0.0;
            bool esPivoteExteriorBajo = false;

            if (RatchetCandleConfirmMode == RatchetCandleConfirmModeEnum.WaitBar5_V4V5 && ratchetWait5LongArmed)
            {
                bool isExpectedBar5 = (CurrentBar == ratchetWait5LongExpireBar);
                ratchetWait5LongArmed = false;
                if (isExpectedBar5 && CurrentBar - ratchetWait5LongSwingBar > 0 && Low[0] > ratchetWait5LongSwingPrice)
                {
                    isDelayedBar5 = true;
                    absoluteSwingBar = ratchetWait5LongSwingBar;
                    swingBarAgo = CurrentBar - absoluteSwingBar;
                    swingLowPrice = ratchetWait5LongSwingPrice;
                    esPivoteExteriorBajo = ratchetWait5LongEsPivoteExterior;
                }
            }

            if (!isDelayedBar5)
            {
                // El Swing Low se confirma en la barra actual, habiendo ocurrido exactamente 'strength' barras atrás
                swingBarAgo = swing4.SwingLowBar(0, 1, strength * 4);
                if (swingBarAgo != strength) return; // Solo evaluamos en la barra exacta donde se confirma el Swing Low

                absoluteSwingBar = CurrentBar - swingBarAgo;
                if (absoluteSwingBar == ratchetLastSwingLowBar) return; // Evita disparar dos veces en el mismo pivote

                swingLowPrice = Low[swingBarAgo];
                esPivoteExteriorBajo = (swingLowPrice < keltnerBig.Lower[swingBarAgo]);
            }

            // Ancho total del canal (Banda 3.5 superior a Banda 3.5 inferior) para cálculos porcentuales dinámicos (v8.3)
            double channelHeight = keltnerBig.Upper[0] - keltnerBig.Lower[0];
            if (channelHeight <= 0) return;

            double lowerSmallAtSwing = keltnerSmall.Lower[swingBarAgo];
            double lowerBigAtSwing   = keltnerBig.Lower[swingBarAgo];
            double zona1ThicknessAtSwing = lowerSmallAtSwing - lowerBigAtSwing;
            double swingDepthPercent = (zona1ThicknessAtSwing > 0) ? ((lowerSmallAtSwing - swingLowPrice) / zona1ThicknessAtSwing) * 100.0 : 0.0;

            double requiredEmaDist = channelHeight * (RatchetEmaMinSeparationPercent / 100.0);
            double requiredEmaMaxPrice = keltnerSmall.Lower[0] - requiredEmaDist;
            double emaSeparationPercent = (channelHeight > 0) ? ((keltnerSmall.Lower[0] - ema200[0]) / channelHeight) * 100.0 : 0.0;
            double normSlopeEma200 = GetNormalizedSlope(ema200);

            double normSlope = GetNormalizedSlope(keltnerBig.Midline);
            double tema9SwingSlope = (tema9[0] - tema9[swingBarAgo]) / (double)swingBarAgo;

            double effectiveMaxSepPct = (RatchetMaxSeparationOverridePct > 0.0) ? RatchetMaxSeparationOverridePct : RatchetMaxSeparationPercent;
            double lowSeparationTicks = (Low[0] - swingLowPrice) / TickSize;
            double separationDistanceLong = Close[0] - swingLowPrice;
            double maxAllowedSeparationLong = channelHeight * (effectiveMaxSepPct / 100.0);
            double separationPercentLong = (channelHeight > 0) ? (separationDistanceLong / channelHeight) * 100.0 : 0.0;

            string radiografiaLog = string.Format("Profundidad: {0:F3}% (mín {1:F1}%) | Sep EMA200: {2:F3}% (mín {3:F1}%) | Pend EMA200: {4:+0.0000;-0.0000;0.0000} (mín {5:F2}) | Persecución: {6:F3}% (máx {7:F1}%) | Sep Base/Swing: {8:F0}tk (mín {9}tk) | Pend Midline: {10:+0.0000;-0.0000;0.0000} | TEMA9 Slope({11}b): {12:+0.0000;-0.0000;0.0000}",
                swingDepthPercent, RatchetMinSwingDepthPercent, emaSeparationPercent, RatchetEmaMinSeparationPercent, normSlopeEma200, RatchetEmaMinSlopeThreshold, separationPercentLong, effectiveMaxSepPct, lowSeparationTicks, RatchetMinLowSeparationTicks, normSlope, swingBarAgo, tema9SwingSlope);

            // 1. FILTRO MACRO INSTITUCIONAL Y ANTI-PICADILLO (v8.3 Porcentual Dinámico):
            bool emaSeparadaAfueraLong = (ema200[0] <= requiredEmaMaxPrice);
            bool emaPendienteAlcista = (normSlopeEma200 >= RatchetEmaMinSlopeThreshold);
            bool macroAlcista = (Close[0] > ema200[0]) && emaSeparadaAfueraLong && emaPendienteAlcista;

            if (!macroAlcista)
            {
                string motivoMacro = (Close[0] <= ema200[0])
                    ? string.Format("Precio ({0:F2}) <= EMA200 ({1:F2}). Tendencia macro contraria.", Close[0], ema200[0])
                    : (!emaSeparadaAfueraLong
                        ? string.Format("Separación EMA200 insuficiente ({0:F3}% < {1:F1}% mín [{2:F2} pts]). Mercado en compresión/picadillo.", emaSeparationPercent, RatchetEmaMinSeparationPercent, requiredEmaDist)
                        : string.Format("Pendiente EMA200 plana/débil ({0:+0.0000;-0.0000;0.0000} < {1:F2} mín). Sin inercia macro alcista.", normSlopeEma200, RatchetEmaMinSlopeThreshold));

                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | FILTRO DESCARTADO (LARGO)]\n>>> MOTIVO: {1}\n>>> RADIOGRAFÍA: {2}",
                    Time[0], motivoMacro, radiografiaLog));
                return;
            }

            // 2. FILTRO DE ZONA BAJA (DESCUENTO PROFUNDO EN ZONA 1 v8.3 Porcentual Dinámico):
            if (swingDepthPercent < RatchetMinSwingDepthPercent)
            {
                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | FILTRO DESCARTADO (LARGO)]\n>>> MOTIVO: Profundidad en Zona 1 insuficiente ({1:F3}% < {2:F1}% mín). Pivote tibio pegado a Zona 2.\n>>> RADIOGRAFÍA: {3}",
                    Time[0], swingDepthPercent, RatchetMinSwingDepthPercent, radiografiaLog));
                return;
            }

            // 3. FILTRO PENDIENTE TEMA 9 (Línea Azul v8.3):
            if (tema9SwingSlope < RatchetMinTemaSlope)
            {
                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | FILTRO DESCARTADO (LARGO)]\n>>> MOTIVO: Pendiente TEMA 9 insuficiente ({1:+0.0000;-0.0000;0.0000} < {2:F2} pts/b requeridos). Rebote tibio sin aceleración.\n>>> RADIOGRAFÍA: {3}",
                    Time[0], tema9SwingSlope, RatchetMinTemaSlope, radiografiaLog));
                return;
            }

            // 4. FILTRO DE DESPEGUE DE BASE SWING (Separación mínima del Low respecto al Swing Low):
            if (lowSeparationTicks < RatchetMinLowSeparationTicks)
            {
                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | FILTRO DESCARTADO (LARGO)]\n>>> MOTIVO: Base de la barra demasiado cerca del suelo ({1:F1}tk < {2}tk requeridos desde Swing Low {3:F2}). Vela pegada al piso.\n>>> RADIOGRAFÍA: {4}",
                    Time[0], lowSeparationTicks, RatchetMinLowSeparationTicks, swingLowPrice, radiografiaLog));
                return;
            }

            // Si estamos pre-armando Barra 5 en Long desde V4, validamos aquí estructura base + color V4 y esperamos a V5
            if (!isDelayedBar5 && RatchetCandleConfirmMode == RatchetCandleConfirmModeEnum.WaitBar5_V4V5)
            {
                if (Close[0] > keltnerBig.Upper[0] || !PassesRatchetCandleRule(true, strength, false))
                    return;

                ratchetWait5LongArmed = true;
                ratchetWait5LongExpireBar = CurrentBar + 1;
                ratchetWait5LongSwingBar = absoluteSwingBar;
                ratchetWait5LongSwingPrice = swingLowPrice;
                ratchetWait5LongEsPivoteExterior = esPivoteExteriorBajo;
                return;
            }

            // 5. FILTRO ANTI-PERSECUCIÓN PORCENTUAL DINÁMICO (v8.3 / v9.1):
            if (separationDistanceLong > maxAllowedSeparationLong)
            {
                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | FILTRO DESCARTADO (LARGO)]\n>>> MOTIVO: Persecución excesiva ({1:F3}% > {2:F1}% máx permitido [{3:F2} pts]). Precio sobre-extendido.\n>>> RADIOGRAFÍA: {4}",
                    Time[0], separationPercentLong, effectiveMaxSepPct, maxAllowedSeparationLong, radiografiaLog));
                return;
            }

            // 6. FILTRO ANTI-KAMIKAZE: No disparar si la barra gatillo ya cerró por fuera de Upper 3.5
            double upperBigCurrent = keltnerBig.Upper[0];
            if (Close[0] > upperBigCurrent)
            {
                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | FILTRO DESCARTADO (LARGO)]\n>>> MOTIVO: Anti-Kamikaze activado. Barra gatillo cerró fuera de Upper 3.5 ({1:F2} > {2:F2}). Clímax extremo.\n>>> RADIOGRAFÍA: {3}",
                    Time[0], Close[0], upperBigCurrent, radiografiaLog));
                return;
            }

            // 7. FILTRO DE ACCIÓN DEL PRECIO (PELDAÑO EN VELA GATILLO):
            bool fallaPeldanoLong = RatchetStrictPeldanoEnabled ? (High[0] < High[1] || Low[0] <= Low[1]) : (High[0] < High[1]);
            if (fallaPeldanoLong)
            {
                string razonPeldano = RatchetStrictPeldanoEnabled
                    ? string.Format("Vela gatillo no formó peldaño alcista estricto (High: {0:F2} vs {1:F2}, Low: {2:F2} vs {3:F2}).", High[0], High[1], Low[0], Low[1])
                    : string.Format("Vela gatillo no alcanzó el máximo de la vela previa (High: {0:F2} < {1:F2}).", High[0], High[1]);

                Print(string.Format("{0} - [CASCADA_VEGA v{1} | FILTRO DESCARTADO (LARGO)]\n>>> MOTIVO: {2} Falta de momentum.\n>>> RADIOGRAFÍA: {3}",
                    Time[0], STRATEGY_VERSION, razonPeldano, radiografiaLog));
                return;
            }

            // 7b. FILTRO DE COLOR DE VELAS (v9.1): Rechaza #vela4-color-contra / #vela5-color-contra según modo elegido
            if (!PassesRatchetCandleRule(true, strength, isDelayedBar5))
            {
                Print(string.Format("{0} - [CASCADA_VEGA v{1} | FILTRO DESCARTADO (LARGO)]\n>>> MOTIVO: Regla de confirmación de velas ({2}) incumplida (vela contraria).\n>>> RADIOGRAFÍA: {3}",
                    Time[0], STRATEGY_VERSION, RatchetCandleConfirmMode, radiografiaLog));
                return;
            }

            // 8. FILTRO DE LÍNEA BLANCA (MIDLINE), BLOQUEO #midline-cerca Y PISTA LIBRE (v8.3 / v9.1):
            double midlineCurrent = keltnerBig.Midline[0];
            string zoneRejectReason;
            int computedZone;
            if (!ValidateRatchetZoneAndRunway(true, out computedZone, out zoneRejectReason))
            {
                Print(string.Format("{0} - [CASCADA_VEGA v{1} | FILTRO DESCARTADO (LARGO)]\n>>> MOTIVO: {2}\n>>> RADIOGRAFÍA: {3}",
                    Time[0], STRATEGY_VERSION, zoneRejectReason, radiografiaLog));
                return;
            }
            ratchetStartingZone = computedZone;

            // ¡GATILLO A MERCADO SIN MIEDO!
            ratchetLastSwingLowBar = absoluteSwingBar;
            ratchetEntryBar = CurrentBar; // Registro de barra de entrada para Chequeo de Salud
            ratchetEarlySwingPassed = false; // Reinicia chequeo de Swing Prematuro
            ratchetPisoConquistado = 0;
            ratchetChokeActive = false;
            ratchetC1Exited = false;
            ratchetC2Exited = false;
            ratchetInitialSlPrice = swingLowPrice - (RatchetSlOffsetTicks * TickSize);

            double distMidlineLongTicks = (midlineCurrent - Close[0]) / TickSize;
            string etiquetaMidlineLong = distMidlineLongTicks >= 0
                ? string.Format("+{0:F1}tk Descuento", distMidlineLongTicks)
                : string.Format("{0:F1}tk Sobreprecio", distMidlineLongTicks);

            ExecuteAceEntry(AceType.As3_Ratchet, MarketPosition.Long, "Ratchet_Long");
            string tipoZonaLog = esPivoteExteriorBajo ? "EXTERIOR BAJO CANAL GRANDE (Suelo Extremo)" : "INTERIOR ENTRE BANDAS (1.75 a 3.5)";
            PrintAndBuffer(string.Format("*************************************************************************************************************\n" +
                                "{0} - [CASCADA_VEGA v{1} | ¡PUM, ADIÓS! LARGO DISPARADO] Origen: {2} {3:F3}% de profundidad, Separacion EMA200 del Canal175: {4:F3}%. Pendiente EMA200: {5:+0.0000;-0.0000;0.0000}. | Entrada: Persecusion: {6:F3}%, Separacion Base/Techo: {7:F0} ticks | Midline: {8} (Pend: {9:+0.0000;-0.0000;0.0000}) | TEMA9 Slope({10}b): {11:+0.0000;-0.0000;0.0000} (> 0) | SL Fijo: {12:F2} | ¡Adentro que estan bailando!!!\n" +
                                "*************************************************************************************************************",
                Time[0], STRATEGY_VERSION, tipoZonaLog, swingDepthPercent, emaSeparationPercent, normSlopeEma200, separationPercentLong, lowSeparationTicks, etiquetaMidlineLong, normSlope, swingBarAgo, tema9SwingSlope, ratchetInitialSlPrice));
            CaptureCascadaRatchetEntrySnapshot(MarketPosition.Long, tipoZonaLog, swingDepthPercent, emaSeparationPercent, normSlopeEma200, separationPercentLong, lowSeparationTicks, distMidlineLongTicks, normSlope, tema9SwingSlope, ratchetCurrentStopPrice > 0 ? ratchetCurrentStopPrice : ratchetInitialSlPrice);
        }

        // =========================================================================
        // AS 3: RATCHET v7.0 (SWING SURFER DE EXPANSIÓN ESTRUCTURAL - CORTOS)
        // =========================================================================
        private void EvaluateAs3_Ratchet_Short()
        {
            if (!RatchetEnabled || !RatchetShortsEnabled) return;

            // 0. CANDADO DE ENFRIAMIENTO POST-STOP / ABORTO PREMATURO (v7.0):
            // Cuarentena estricta obligatoria tras Stop Loss o Aborto Prematuro. Evita ametrallamiento.
            if (CurrentBar < ratchetShortCooldownUntilBar)
            {
                ratchetWait5ShortArmed = false;
                return;
            }

            // Requerimos suficientes barras para evaluar el swing
            int strength = Math.Max(1, RatchetSwingStrength);
            if (CurrentBar < (strength * 2) + 5) return;

            bool isDelayedBar5 = false;
            int swingBarAgo = -1;
            int absoluteSwingBar = -1;
            double swingHighPrice = 0.0;
            bool esPivoteExteriorAlto = false;

            if (RatchetCandleConfirmMode == RatchetCandleConfirmModeEnum.WaitBar5_V4V5 && ratchetWait5ShortArmed)
            {
                bool isExpectedBar5 = (CurrentBar == ratchetWait5ShortExpireBar);
                ratchetWait5ShortArmed = false;
                if (isExpectedBar5 && CurrentBar - ratchetWait5ShortSwingBar > 0 && High[0] < ratchetWait5ShortSwingPrice)
                {
                    isDelayedBar5 = true;
                    absoluteSwingBar = ratchetWait5ShortSwingBar;
                    swingBarAgo = CurrentBar - absoluteSwingBar;
                    swingHighPrice = ratchetWait5ShortSwingPrice;
                    esPivoteExteriorAlto = ratchetWait5ShortEsPivoteExterior;
                }
            }

            if (!isDelayedBar5)
            {
                // El Swing High se confirma en la barra actual, habiendo ocurrido exactamente 'strength' barras atrás
                swingBarAgo = swing4.SwingHighBar(0, 1, strength * 4);
                if (swingBarAgo != strength) return; // Solo evaluamos en la barra exacta donde se confirma el Swing High

                absoluteSwingBar = CurrentBar - swingBarAgo;
                if (absoluteSwingBar == ratchetLastSwingHighBar) return; // Evita disparar dos veces en el mismo pivote

                swingHighPrice = High[swingBarAgo];
                esPivoteExteriorAlto = (swingHighPrice > keltnerBig.Upper[swingBarAgo]);
            }

            // Ancho total del canal (Banda 3.5 superior a Banda 3.5 inferior) para cálculos porcentuales dinámicos (v8.3)
            double channelHeight = keltnerBig.Upper[0] - keltnerBig.Lower[0];
            if (channelHeight <= 0) return;

            double upperSmallAtSwing = keltnerSmall.Upper[swingBarAgo];
            double upperBigAtSwing   = keltnerBig.Upper[swingBarAgo];
            double zona1ThicknessAtSwing = upperBigAtSwing - upperSmallAtSwing;
            double swingDepthPercentShort = (zona1ThicknessAtSwing > 0) ? ((swingHighPrice - upperSmallAtSwing) / zona1ThicknessAtSwing) * 100.0 : 0.0;

            double requiredEmaDist = channelHeight * (RatchetEmaMinSeparationPercent / 100.0);
            double requiredEmaMinPrice = keltnerSmall.Upper[0] + requiredEmaDist;
            double emaSeparationPercentShort = (channelHeight > 0) ? ((ema200[0] - keltnerSmall.Upper[0]) / channelHeight) * 100.0 : 0.0;
            double normSlopeEma200 = GetNormalizedSlope(ema200);

            double normSlope = GetNormalizedSlope(keltnerBig.Midline);
            double tema9SwingSlope = (tema9[0] - tema9[swingBarAgo]) / (double)swingBarAgo;

            double effectiveMaxSepPct = (RatchetMaxSeparationOverridePct > 0.0) ? RatchetMaxSeparationOverridePct : RatchetMaxSeparationPercent;
            double highSeparationTicks = (swingHighPrice - High[0]) / TickSize;
            double separationDistanceShort = swingHighPrice - Close[0];
            double maxAllowedSeparationShort = channelHeight * (effectiveMaxSepPct / 100.0);
            double separationPercentShort = (channelHeight > 0) ? (separationDistanceShort / channelHeight) * 100.0 : 0.0;

            string radiografiaLogShort = string.Format("Profundidad: {0:F3}% (mín {1:F1}%) | Sep EMA200: {2:F3}% (mín {3:F1}%) | Pend EMA200: {4:+0.0000;-0.0000;0.0000} (mín {5:F2}) | Persecución: {6:F3}% (máx {7:F1}%) | Sep Base/Techo: {8:F0}tk (mín {9}tk) | Pend Midline: {10:+0.0000;-0.0000;0.0000} | TEMA9 Slope({11}b): {12:+0.0000;-0.0000;0.0000}",
                swingDepthPercentShort, RatchetMinSwingDepthPercent, emaSeparationPercentShort, RatchetEmaMinSeparationPercent, normSlopeEma200, -RatchetEmaMinSlopeThreshold, separationPercentShort, effectiveMaxSepPct, highSeparationTicks, RatchetMinLowSeparationTicks, normSlope, swingBarAgo, tema9SwingSlope);

            // 1. FILTRO MACRO INSTITUCIONAL Y ANTI-PICADILLO (v8.3 Porcentual Dinámico):
            bool emaSeparadaAfueraShort = (ema200[0] >= requiredEmaMinPrice);
            bool emaPendienteBajista = (normSlopeEma200 <= -RatchetEmaMinSlopeThreshold);
            bool macroBajista = (Close[0] < ema200[0]) && emaSeparadaAfueraShort && emaPendienteBajista;

            if (!macroBajista)
            {
                string motivoMacro = (Close[0] >= ema200[0])
                    ? string.Format("Precio ({0:F2}) >= EMA200 ({1:F2}). Tendencia macro contraria.", Close[0], ema200[0])
                    : (!emaSeparadaAfueraShort
                        ? string.Format("Separación EMA200 insuficiente ({0:F3}% < {1:F1}% mín [{2:F2} pts]). Mercado en compresión/picadillo.", emaSeparationPercentShort, RatchetEmaMinSeparationPercent, requiredEmaDist)
                        : string.Format("Pendiente EMA200 plana/débil ({0:+0.0000;-0.0000;0.0000} > -{1:F2} mín). Sin inercia macro bajista.", normSlopeEma200, RatchetEmaMinSlopeThreshold));

                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | FILTRO DESCARTADO (CORTO)]\n>>> MOTIVO: {1}\n>>> RADIOGRAFÍA: {2}",
                    Time[0], motivoMacro, radiografiaLogShort));
                return;
            }

            // 2. FILTRO DE ZONA ALTA (SOBRECOMPRA PROFUNDA EN ZONA 1 v8.3 Porcentual Dinámico):
            if (swingDepthPercentShort < RatchetMinSwingDepthPercent)
            {
                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | FILTRO DESCARTADO (CORTO)]\n>>> MOTIVO: Profundidad en Zona 1 insuficiente ({1:F3}% < {2:F1}% mín). Pivote tibio pegado a Zona 2.\n>>> RADIOGRAFÍA: {3}",
                    Time[0], swingDepthPercentShort, RatchetMinSwingDepthPercent, radiografiaLogShort));
                return;
            }

            // 3. FILTRO PENDIENTE TEMA 9 (Línea Azul v8.3):
            if (tema9SwingSlope > -RatchetMinTemaSlope)
            {
                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | FILTRO DESCARTADO (CORTO)]\n>>> MOTIVO: Pendiente TEMA 9 insuficiente ({1:+0.0000;-0.0000;0.0000} > -{2:F2} pts/b requeridos). Rechazo tibio sin aceleración bajista.\n>>> RADIOGRAFÍA: {3}",
                    Time[0], tema9SwingSlope, RatchetMinTemaSlope, radiografiaLogShort));
                return;
            }

            // 4. FILTRO DE DESPEGUE DE TECHO SWING (Separación mínima del High respecto al Swing High):
            if (highSeparationTicks < RatchetMinLowSeparationTicks)
            {
                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | FILTRO DESCARTADO (CORTO)]\n>>> MOTIVO: Techo de la barra demasiado cerca del Swing High ({1:F1}tk < {2}tk requeridos desde Swing High {3:F2}). Vela pegada al techo.\n>>> RADIOGRAFÍA: {4}",
                    Time[0], highSeparationTicks, RatchetMinLowSeparationTicks, swingHighPrice, radiografiaLogShort));
                return;
            }

            // Si estamos pre-armando Barra 5 en Short desde V4, validamos aquí estructura base + color V4 y esperamos a V5
            if (!isDelayedBar5 && RatchetCandleConfirmMode == RatchetCandleConfirmModeEnum.WaitBar5_V4V5)
            {
                if (Close[0] < keltnerBig.Lower[0] || !PassesRatchetCandleRule(false, strength, false))
                    return;

                ratchetWait5ShortArmed = true;
                ratchetWait5ShortExpireBar = CurrentBar + 1;
                ratchetWait5ShortSwingBar = absoluteSwingBar;
                ratchetWait5ShortSwingPrice = swingHighPrice;
                ratchetWait5ShortEsPivoteExterior = esPivoteExteriorAlto;
                return;
            }

            // 5. FILTRO ANTI-PERSECUCIÓN PORCENTUAL DINÁMICO (v8.3 / v9.1):
            if (separationDistanceShort > maxAllowedSeparationShort)
            {
                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | FILTRO DESCARTADO (CORTO)]\n>>> MOTIVO: Persecución excesiva ({1:F3}% > {2:F1}% máx permitido [{3:F2} pts]). Precio sobre-extendido.\n>>> RADIOGRAFÍA: {4}",
                    Time[0], separationPercentShort, effectiveMaxSepPct, maxAllowedSeparationShort, radiografiaLogShort));
                return;
            }

            // 6. FILTRO ANTI-KAMIKAZE: No disparar si la barra gatillo ya cerró por fuera de Lower 3.5
            double lowerBigCurrent = keltnerBig.Lower[0];
            if (Close[0] < lowerBigCurrent)
            {
                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | FILTRO DESCARTADO (CORTO)]\n>>> MOTIVO: Anti-Kamikaze activado. Barra gatillo cerró fuera de Lower 3.5 ({1:F2} < {2:F2}). Clímax extremo.\n>>> RADIOGRAFÍA: {3}",
                    Time[0], Close[0], lowerBigCurrent, radiografiaLogShort));
                return;
            }

            // 7. FILTRO DE ACCIÓN DEL PRECIO (PELDAÑO EN VELA GATILLO):
            bool fallaPeldanoShort = RatchetStrictPeldanoEnabled ? (Low[0] > Low[1] || High[0] >= High[1]) : (Low[0] > Low[1]);
            if (fallaPeldanoShort)
            {
                string razonPeldano = RatchetStrictPeldanoEnabled
                    ? string.Format("Vela gatillo no formó peldaño bajista estricto (Low: {0:F2} vs {1:F2}, High: {2:F2} vs {3:F2}).", Low[0], Low[1], High[0], High[1])
                    : string.Format("Vela gatillo no alcanzó el mínimo de la vela previa (Low: {0:F2} > {1:F2}).", Low[0], Low[1]);

                Print(string.Format("{0} - [CASCADA_VEGA v{1} | FILTRO DESCARTADO (CORTO)]\n>>> MOTIVO: {2} Falta de momentum.\n>>> RADIOGRAFÍA: {3}",
                    Time[0], STRATEGY_VERSION, razonPeldano, radiografiaLogShort));
                return;
            }

            // 7b. FILTRO DE COLOR DE VELAS (v9.1): Rechaza #vela4-color-contra / #vela5-color-contra según modo elegido
            if (!PassesRatchetCandleRule(false, strength, isDelayedBar5))
            {
                Print(string.Format("{0} - [CASCADA_VEGA v{1} | FILTRO DESCARTADO (CORTO)]\n>>> MOTIVO: Regla de confirmación de velas ({2}) incumplida (vela contraria).\n>>> RADIOGRAFÍA: {3}",
                    Time[0], STRATEGY_VERSION, RatchetCandleConfirmMode, radiografiaLogShort));
                return;
            }

            // 8. FILTRO DE LÍNEA BLANCA (MIDLINE), BLOQUEO #midline-cerca Y PISTA LIBRE (v8.3 / v9.1):
            double midlineCurrent = keltnerBig.Midline[0];
            string zoneRejectReason;
            int computedZone;
            if (!ValidateRatchetZoneAndRunway(false, out computedZone, out zoneRejectReason))
            {
                Print(string.Format("{0} - [CASCADA_VEGA v{1} | FILTRO DESCARTADO (CORTO)]\n>>> MOTIVO: {2}\n>>> RADIOGRAFÍA: {3}",
                    Time[0], STRATEGY_VERSION, zoneRejectReason, radiografiaLogShort));
                return;
            }
            ratchetStartingZone = computedZone;

            // ¡GATILLO A MERCADO SIN MIEDO!
            ratchetLastSwingHighBar = absoluteSwingBar;
            ratchetEntryBar = CurrentBar; // Registro de barra de entrada para Chequeo de Salud
            ratchetEarlySwingPassed = false; // Reinicia chequeo de Swing Prematuro
            ratchetPisoConquistado = 0;
            ratchetChokeActive = false;
            ratchetC1Exited = false;
            ratchetC2Exited = false;
            ratchetInitialSlPrice = swingHighPrice + (RatchetSlOffsetTicks * TickSize);

            double distMidlineShortTicks = (Close[0] - midlineCurrent) / TickSize;
            string etiquetaMidlineShort = distMidlineShortTicks >= 0
                ? string.Format("+{0:F1}tk Sobreprecio", distMidlineShortTicks)
                : string.Format("{0:F1}tk Descuento", distMidlineShortTicks);

            ExecuteAceEntry(AceType.As3_Ratchet, MarketPosition.Short, "Ratchet_Short");
            string tipoZonaLog = esPivoteExteriorAlto ? "EXTERIOR SOBRE CANAL GRANDE (Techo Extremo)" : "INTERIOR ENTRE BANDAS (1.75 a 3.5)";
            PrintAndBuffer(string.Format("*************************************************************************************************************\n" +
                                "{0} - [CASCADA_VEGA v{1} | ¡PUM, ADIÓS! CORTO DISPARADO] Origen: {2} {3:F3}% de profundidad, Separacion EMA200 del Canal175: {4:F3}%. Pendiente EMA200: {5:+0.0000;-0.0000;0.0000}. | Entrada: Persecusion: {6:F3}%, Separacion Base/Techo: {7:F0} ticks | Midline: {8} (Pend: {9:+0.0000;-0.0000;0.0000}) | TEMA9 Slope({10}b): {11:+0.0000;-0.0000;0.0000} (< 0) | SL Fijo: {12:F2} | ¡Adentro que estan bailando!!!\n" +
                                "*************************************************************************************************************",
                Time[0], STRATEGY_VERSION, tipoZonaLog, swingDepthPercentShort, emaSeparationPercentShort, normSlopeEma200, separationPercentShort, highSeparationTicks, etiquetaMidlineShort, normSlope, swingBarAgo, tema9SwingSlope, ratchetInitialSlPrice));
            CaptureCascadaRatchetEntrySnapshot(MarketPosition.Short, tipoZonaLog, swingDepthPercentShort, emaSeparationPercentShort, normSlopeEma200, separationPercentShort, highSeparationTicks, distMidlineShortTicks, normSlope, tema9SwingSlope, ratchetCurrentStopPrice > 0 ? ratchetCurrentStopPrice : ratchetInitialSlPrice);
        }

        // =========================================================================
        // AS 5: EXTREMO A EXTREMO (PROPUESTA-C7 - GIROS DESDE AFUERA 3.5 -> 3.5 OPUESTA)
        // =========================================================================
        private bool PassesExtremoEmaFilter(bool isLong)
        {
            if (ExtremoEmaMode == ExtremoEmaFilterModeEnum.CualquierEma)
                return true;

            if (isLong)
            {
                if (Close[0] >= ema200[0]) return false;
                if (ExtremoEmaMode == ExtremoEmaFilterModeEnum.ContraEma200_Afuera175)
                    return ema200[0] > keltnerSmall.Upper[0];
                if (ExtremoEmaMode == ExtremoEmaFilterModeEnum.ContraEma200_Afuera35)
                    return ema200[0] > keltnerBig.Upper[0];
                return true;
            }
            else
            {
                if (Close[0] <= ema200[0]) return false;
                if (ExtremoEmaMode == ExtremoEmaFilterModeEnum.ContraEma200_Afuera175)
                    return ema200[0] < keltnerSmall.Lower[0];
                if (ExtremoEmaMode == ExtremoEmaFilterModeEnum.ContraEma200_Afuera35)
                    return ema200[0] < keltnerBig.Lower[0];
                return true;
            }
        }

        private void EvaluateAs5_ExtremoExtremo()
        {
            if (!ExtremoEnabled) return;

            if (CurrentBar < extremoCooldownUntilBar)
            {
                extremoWait5LongArmed = false;
                extremoWait5ShortArmed = false;
                return;
            }

            int strength = Math.Max(1, ExtremoSwingStrength);
            if (CurrentBar < (strength * 2) + 20) return;

            EvaluateAs5_Long(strength);
            if (Position.MarketPosition == MarketPosition.Flat)
                EvaluateAs5_Short(strength);
        }

        private void EvaluateAs5_Long(int strength)
        {
            bool isDelayedBar5 = false;
            int swingBarAgo = -1;
            int absoluteSwingBar = -1;
            double swingLowPrice = 0.0;

            if (ExtremoWaitBar5 && extremoWait5LongArmed)
            {
                bool isExpectedBar5 = (CurrentBar == extremoWait5LongExpireBar);
                extremoWait5LongArmed = false;
                if (isExpectedBar5 && CurrentBar - extremoWait5LongSwingBar > 0 && Low[0] > extremoWait5LongSwingPrice)
                {
                    isDelayedBar5 = true;
                    absoluteSwingBar = extremoWait5LongSwingBar;
                    swingBarAgo = CurrentBar - absoluteSwingBar;
                    swingLowPrice = extremoWait5LongSwingPrice;
                }
            }

            if (!isDelayedBar5)
            {
                swingBarAgo = swingExtremo.SwingLowBar(0, 1, strength * 4);
                if (swingBarAgo != strength) return;

                absoluteSwingBar = CurrentBar - swingBarAgo;
                if (absoluteSwingBar == extremoLastSwingLowBar) return;

                swingLowPrice = Low[swingBarAgo];
                // Requisito obligatorio C7: el Swing Low debe haber perforado afuera de Lower 3.5
                if (swingLowPrice >= keltnerBig.Lower[swingBarAgo]) return;
            }

            if (!PassesExtremoEmaFilter(true)) return;

            double adxVal = adx14[0];
            if (ExtremoMaxAdx > 0 && adxVal > ExtremoMaxAdx) return;
            if (ExtremoRequireAdxFalling && adxVal >= adx14[1]) return;

            double normSlope = GetNormalizedSlope(keltnerBig.Midline);
            if (ExtremoMaxChannelSlope > 0 && normSlope < -ExtremoMaxChannelSlope) return;

            // Vela alcista con empuje
            if (Close[0] <= Open[0] || High[0] < High[1]) return;

            if (ExtremoWaitBar5 && !isDelayedBar5)
            {
                extremoWait5LongArmed = true;
                extremoWait5LongExpireBar = CurrentBar + 1;
                extremoWait5LongSwingBar = absoluteSwingBar;
                extremoWait5LongSwingPrice = swingLowPrice;
                return;
            }

            if (ExtremoRequirePreMidline && Close[0] >= keltnerBig.Midline[0]) return;

            double targetBand = (ExtremoTargetMode == ExtremoTargetModeEnum.Banda175Opuesta)
                ? keltnerSmall.Upper[0]
                : keltnerBig.Upper[0];
            double roomTicks = (targetBand - Close[0]) / TickSize;
            if (roomTicks < ExtremoMinRoomToTargetTicks) return;

            extremoLastSwingLowBar = absoluteSwingBar;
            extremoInitialSlPrice = swingLowPrice - (ExtremoSlOffsetTicks * TickSize);

            ExecuteAceEntry(AceType.As5_ExtremoExtremo, MarketPosition.Long, "Extremo_Long");
            PrintAndBuffer(string.Format("{0} - [CASCADA_VEGA v{1} | AS 5 EXTREMO A EXTREMO LONG] Swing Low exterior: {2:F2} | Close: {3:F2} | ADX: {4:F1} | Pend Mid: {5:+0.0000;-0.0000;0.0000} | Pista a Target: {6:F1}tk | SL Inicial: {7:F2}",
                Time[0], STRATEGY_VERSION, swingLowPrice, Close[0], adxVal, normSlope, roomTicks, extremoCurrentStopPrice));
            CaptureExtremoEntrySnapshot(MarketPosition.Long, adxVal, normSlope, roomTicks, extremoCurrentStopPrice);
        }

        private void EvaluateAs5_Short(int strength)
        {
            bool isDelayedBar5 = false;
            int swingBarAgo = -1;
            int absoluteSwingBar = -1;
            double swingHighPrice = 0.0;

            if (ExtremoWaitBar5 && extremoWait5ShortArmed)
            {
                bool isExpectedBar5 = (CurrentBar == extremoWait5ShortExpireBar);
                extremoWait5ShortArmed = false;
                if (isExpectedBar5 && CurrentBar - extremoWait5ShortSwingBar > 0 && High[0] < extremoWait5ShortSwingPrice)
                {
                    isDelayedBar5 = true;
                    absoluteSwingBar = extremoWait5ShortSwingBar;
                    swingBarAgo = CurrentBar - absoluteSwingBar;
                    swingHighPrice = extremoWait5ShortSwingPrice;
                }
            }

            if (!isDelayedBar5)
            {
                swingBarAgo = swingExtremo.SwingHighBar(0, 1, strength * 4);
                if (swingBarAgo != strength) return;

                absoluteSwingBar = CurrentBar - swingBarAgo;
                if (absoluteSwingBar == extremoLastSwingHighBar) return;

                swingHighPrice = High[swingBarAgo];
                // Requisito obligatorio C7: el Swing High debe haber perforado afuera de Upper 3.5
                if (swingHighPrice <= keltnerBig.Upper[swingBarAgo]) return;
            }

            if (!PassesExtremoEmaFilter(false)) return;

            double adxVal = adx14[0];
            if (ExtremoMaxAdx > 0 && adxVal > ExtremoMaxAdx) return;
            if (ExtremoRequireAdxFalling && adxVal >= adx14[1]) return;

            double normSlope = GetNormalizedSlope(keltnerBig.Midline);
            if (ExtremoMaxChannelSlope > 0 && normSlope > ExtremoMaxChannelSlope) return;

            // Vela bajista con empuje
            if (Close[0] >= Open[0] || Low[0] > Low[1]) return;

            if (ExtremoWaitBar5 && !isDelayedBar5)
            {
                extremoWait5ShortArmed = true;
                extremoWait5ShortExpireBar = CurrentBar + 1;
                extremoWait5ShortSwingBar = absoluteSwingBar;
                extremoWait5ShortSwingPrice = swingHighPrice;
                return;
            }

            if (ExtremoRequirePreMidline && Close[0] <= keltnerBig.Midline[0]) return;

            double targetBand = (ExtremoTargetMode == ExtremoTargetModeEnum.Banda175Opuesta)
                ? keltnerSmall.Lower[0]
                : keltnerBig.Lower[0];
            double roomTicks = (Close[0] - targetBand) / TickSize;
            if (roomTicks < ExtremoMinRoomToTargetTicks) return;

            extremoLastSwingHighBar = absoluteSwingBar;
            extremoInitialSlPrice = swingHighPrice + (ExtremoSlOffsetTicks * TickSize);

            ExecuteAceEntry(AceType.As5_ExtremoExtremo, MarketPosition.Short, "Extremo_Short");
            PrintAndBuffer(string.Format("{0} - [CASCADA_VEGA v{1} | AS 5 EXTREMO A EXTREMO SHORT] Swing High exterior: {2:F2} | Close: {3:F2} | ADX: {4:F1} | Pend Mid: {5:+0.0000;-0.0000;0.0000} | Pista a Target: {6:F1}tk | SL Inicial: {7:F2}",
                Time[0], STRATEGY_VERSION, swingHighPrice, Close[0], adxVal, normSlope, roomTicks, extremoCurrentStopPrice));
            CaptureExtremoEntrySnapshot(MarketPosition.Short, adxVal, normSlope, roomTicks, extremoCurrentStopPrice);
        }

        // =========================================================================
        // AS 4: CASCADA (EL CAZADOR DE RÁPIDOS DE RÍO - PENDIENTE NORMALIZADA + CANDADO $180)
        // =========================================================================
        private void EvaluateAs4_Cascada50()
        {
            if (!CascadaEnabled) return;

            // 1. FILTRO HORARIO EXCLUSIVO DE CASCADA: No opera antes de las 10:00 AM EST (Evita trampas de acomodación de pre-mercado)
            int timeNow = ToTime(Time[0]);
            if (timeNow < CascadaStartTime)
            {
                return;
            }

            // 1.1 FILTRO MODO OPERATIVO DE CASCADA (v7.0):
            if (CascadaModoOperativo == CascadaModoEnum.SoloApertura)
            {
                // A) Límite de disparos en apertura (por defecto 1 trade)
                if (cascadaTradesToday >= CascadaMaxTradesApertura)
                {
                    return;
                }

                // B) Límite de ventana horaria (por defecto CascadaVentanaMinutos = 10 min -> 10:00 AM a 10:10 AM)
                int startHours = CascadaStartTime / 10000;
                int startMinutes = (CascadaStartTime % 10000) / 100;
                TimeSpan windowCutoff = new TimeSpan(startHours, startMinutes, 0).Add(TimeSpan.FromMinutes(CascadaVentanaMinutos));
                if (Time[0].TimeOfDay >= windowCutoff)
                {
                    return;
                }
            }

            // 2. FILTRO DE SACIEDAD: Si Cascada logró una victoria previa (>= $180 USD), permanece en cuarentena de 60 min
            if (Time[0] < cascadaQuarantineEndTime)
            {
                return;
            }
            else if (cascadaQuarantineEndTime != DateTime.MinValue && Time[0] >= cascadaQuarantineEndTime && !soundQuarantineEndPlayed)
            {
                soundQuarantineEndPlayed = true;
                PlayStrategySound(SoundQuarantineEnd);
            }

            double midline    = keltnerBig.Midline[0];
            double upperSmall = keltnerSmall.Upper[0];
            double lowerSmall = keltnerSmall.Lower[0];
            double upperBig   = keltnerBig.Upper[0];
            double lowerBig   = keltnerBig.Lower[0];
            double normSlope  = GetNormalizedSlope(keltnerBig.Midline);

            // =========================================================================
            // DISPARO CORTO: AS 4 CASCADA SURFER v1.0 (BAJISTA INSTITUCIONAL)
            // 1. Regla de 1 Solo Tiro Base + 1 Segundo Boleto Quirúrgico con Enfriamiento >= 5 Barras
            // 2. Filtro Macro:
            //    - Estricto (Check ON): Línea Roja EMA 200 por encima de la Línea Media (ema200[0] > midline)
            //    - Dinámico (Check OFF, por defecto): Precio por debajo de EMA 200 (Close[0] < ema200[0])
            // 3. Pendiente Línea Media: Arranque <= -0.1500 (2b) + Confirmación Gatillo < -0.1600 (Opción A)
            // 4. Techo Máximo Exterior: No más de 30 ticks fuera de Lower 3.5
            // 5. Filtro Micro TEMA 9: Pendiente negativa en 5 barras (CurrentBar >= 5 && tema9[0] < tema9[5])
            // 6. Ubicación: Precio a favor de la tendencia (Close[0] <= midline)
            // 7. Cuarentena de Saciedad: Si ganó >= $180 USD, congelado por 10 min y cero reintentos
            // =========================================================================
            if (normSlope <= -CascadaSlopeThreshold)
            {
                bool inQuarantineShort   = Time[0] < cascadaQuarantineEndTime;
                bool isShortFirstTicket  = !cascadaCycleShortFired && !inQuarantineShort;
                bool isShortSecondTicket = cascadaCycleShortFired && cascadaSecondChanceShortAvailable && !cascadaSecondChanceShortUsed 
                                          && !inQuarantineShort && (CurrentBar - cascadaLastExitBar >= CascadaSecondTicketCooldownBars);

                bool macroBajista          = CascadaFiltroMacroEstricto ? (ema200[0] > midline) : (Close[0] < ema200[0]);
                bool precioEnZona          = Close[0] <= midline;
                bool pendienteRapido       = (cascadaConsecutiveSlopeBarsShort >= CascadaSlopeConfirmBars) && (normSlope < -CascadaSlopeTriggerThreshold);
                
                // Pendiente LinReg sobre TEMA 9 usando CascadaTemaLinRegBars configurable (por defecto 3). Requiere estrictamente < -0.06
                int temaLookback = Math.Max(1, CascadaTemaLinRegBars);
                double tema9LinRegSlope    = CurrentBar >= temaLookback ? (tema9[0] - tema9[temaLookback]) / (double)temaLookback : 0.0;
                bool tema9SlopeBajista     = CurrentBar >= temaLookback && (tema9LinRegSlope < -0.06);
                double ticksAfueraLower    = (lowerBig - Close[0]) / TickSize;

                // ANTI-REGRESO DE CLÍMAX ABISMO (v4.2): Si el precio visitó > 30 ticks fuera, el ciclo queda vetado en el regreso
                if (ticksAfueraLower > CascadaMaxOutsideTicks)
                {
                    cascadaClimaxLowerReached = true;
                }
                bool sobreextensionPermitida = (ticksAfueraLower <= CascadaMaxOutsideTicks) && !cascadaClimaxLowerReached;

                // FILTRO ANTI-GANCHO EN SOBREVENTA (Módulo 1 v3.0 / v3.2):
                // Zona de exclusión simétrica de 20 ticks (10 ticks arriba y 10 ticks abajo del Swing Low).
                // ¡Cascada veta el disparo corto para evitar estrellarse contra el suelo o caer en falso rompimiento (Bear Trap)!
                int swingLowBarAgo = swing4.SwingLowBar(0, 1, 40);
                bool hookSueloBloqueaCorto = false;
                double swingLowPrice = 0.0;
                double distanciaAlSueloTicks = 0.0;

                if (swingLowBarAgo >= 0 && swingLowBarAgo <= 40)
                {
                    swingLowPrice = Low[swingLowBarAgo];
                    double lowerSmallAtSwing = keltnerSmall.Lower[swingLowBarAgo];

                    if (swingLowPrice <= lowerSmallAtSwing)
                    {
                        distanciaAlSueloTicks = Math.Abs(Close[0] - swingLowPrice) / TickSize;
                        if (distanciaAlSueloTicks < CascadaAntiHookMinDistanceTicks)
                        {
                            hookSueloBloqueaCorto = true;
                        }
                    }
                }

                if ((isShortFirstTicket || isShortSecondTicket) && macroBajista && precioEnZona && pendienteRapido && tema9SlopeBajista && sobreextensionPermitida && !hookSueloBloqueaCorto)
                {
                    cascadaCycleShortFired = true;
                    if (isShortSecondTicket)
                    {
                        cascadaSecondChanceShortAvailable = false;
                        cascadaSecondChanceShortUsed = true;
                    }

                    // Verificamos si entró en sobreextensión exterior (>= 8 ticks fuera de Lower 3.5)
                    cascadaEnteredOutside = (ticksAfueraLower >= CascadaOutsideThresholdTicks);

                    ExecuteAceEntry(AceType.As4_Cascada50, MarketPosition.Short, "Cascada50_Short");
                    PrintAndBuffer(string.Format("{0} - [CASCADA_VEGA v{10} | ¡PUM, ADIÓS! {7} CORTO DISPARADO] Entrada @ ~{1:F2} | Lower 1.75: {2:F2} | Midline: {3:F2} | Pendiente: {4:F4} (2b) | TEMA9 LinReg({9}b): {5:F4} < -0.06 (TEMA9: {6:F2}) | Afuera 3.5: {8:F1}tk. ¡Qué grosería de trade!",
                        Time[0], Close[0], lowerSmall, midline, normSlope, tema9LinRegSlope, tema9[0], (isShortSecondTicket ? string.Format("2DO BOLETO QUIRÚRGICO ({0}b Cooldown)", CascadaSecondTicketCooldownBars) : "RÁPIDO"), ticksAfueraLower, temaLookback, STRATEGY_VERSION));
                    CaptureCascadaSurferEntrySnapshot(MarketPosition.Short, isShortSecondTicket, normSlope, tema9LinRegSlope, ticksAfueraLower);
                    return;
                }
                else
                {
                    // LOG FORENSE QUIRÚRGICO: Se activa SIEMPRE que la pendiente pase -0.1500 y la orden NO dispare
                    string motivo = "";
                    if (inQuarantineShort)
                        motivo = string.Format("Cuarentena de Saciedad activa hasta {0:HH:mm:ss} EST", cascadaQuarantineEndTime);
                    else if (!isShortFirstTicket && !isShortSecondTicket)
                    {
                        if (cascadaCycleShortFired && !cascadaSecondChanceShortAvailable)
                            motivo = "Ciclo Corto agotado (esperando reseteo en Línea Media)";
                        else if (cascadaSecondChanceShortUsed)
                            motivo = "2do Boleto ya utilizado en este ciclo";
                        else if (CurrentBar - cascadaLastExitBar < CascadaSecondTicketCooldownBars)
                            motivo = string.Format("2do Boleto en enfriamiento ({0}/{1} barras)", CurrentBar - cascadaLastExitBar, CascadaSecondTicketCooldownBars);
                    }
                    else if (!macroBajista)
                    {
                        if (CascadaFiltroMacroEstricto)
                            motivo = string.Format("Macro no alineada: EMA200 ({0:F2}) <= Midline ({1:F2}) [Filtro Estricto]", ema200[0], midline);
                        else
                            motivo = string.Format("Precio ({0:F2}) >= EMA200 ({1:F2}) (Precio debe estar bajo EMA200)", Close[0], ema200[0]);
                    }
                    else if (!precioEnZona)
                        motivo = string.Format("Precio ({0:F2}) > Midline ({1:F2}) (Precio debe estar bajo Línea Media)", Close[0], midline);
                    else if (cascadaConsecutiveSlopeBarsShort < CascadaSlopeConfirmBars)
                        motivo = string.Format("Barra {0} de pendiente (esperando confirmación barra {1})", cascadaConsecutiveSlopeBarsShort, CascadaSlopeConfirmBars);
                    else if (!sobreextensionPermitida)
                        motivo = cascadaClimaxLowerReached ? string.Format("Anti-Regreso Clímax Abismo Vetado ({0:F1}tk): Visitó estratosfera exterior y viene rebotando", ticksAfueraLower) : string.Format("Techo Exterior Vetado ({0:F1}tk > {1}tk máx)", ticksAfueraLower, CascadaMaxOutsideTicks);
                    else if (hookSueloBloqueaCorto)
                        motivo = string.Format("Filtro Anti-Gancho Suelo: Swing Low en {0:F2} (hace {1}b en sobreventa <= Lower 1.75). En zona de exclusión de 20tk (distancia: {2:F1}tk < {3}tk mín)", swingLowPrice, swingLowBarAgo, distanciaAlSueloTicks, CascadaAntiHookMinDistanceTicks);
                    else if (!pendienteRapido)
                        motivo = string.Format("Pendiente {0:F4} insuficiente (Requiere < -{1:F4})", normSlope, CascadaSlopeTriggerThreshold);
                    else if (!tema9SlopeBajista)
                        motivo = string.Format("TEMA 9 LinReg({2}b): {0:F4} >= -0.06 (Requiere < -0.06 estrictamente, TEMA9: {1:F2})", tema9LinRegSlope, tema9[0], temaLookback);

                    Print(string.Format("{0} - [CASCADA DIAGNÓSTICO | CORTO CONTENIDO] Pendiente: {1:F4} ({2}b) | {3}",
                        Time[0], normSlope, cascadaConsecutiveSlopeBarsShort, motivo));
                }
            }

            // =========================================================================
            // DISPARO LARGO: AS 4 CASCADA SURFER v1.0 (ALCISTA INSTITUCIONAL)
            // 1. Regla de 1 Solo Tiro Base + 1 Segundo Boleto Quirúrgico con Enfriamiento >= 5 Barras
            // 2. Filtro Macro:
            //    - Estricto (Check ON): Línea Roja EMA 200 por debajo de la Línea Media (ema200[0] < midline)
            //    - Dinámico (Check OFF, por defecto): Precio por encima de EMA 200 (Close[0] > ema200[0])
            // 3. Pendiente Línea Media: Arranque >= +0.1500 (2b) + Confirmación Gatillo > +0.1600 (Opción A)
            // 4. Techo Máximo Exterior: No más de 30 ticks fuera de Upper 3.5
            // 5. Filtro Micro TEMA 9: Pendiente positiva en 5 barras (CurrentBar >= 5 && tema9[0] > tema9[5])
            // 6. Ubicación: Precio a favor de la tendencia (Close[0] >= midline)
            // 7. Cuarentena de Saciedad: Si ganó >= $180 USD, congelado por 10 min y cero reintentos
            // =========================================================================
            if (normSlope >= CascadaSlopeThreshold)
            {
                bool inQuarantineLong   = Time[0] < cascadaQuarantineEndTime;
                bool isLongFirstTicket  = !cascadaCycleLongFired && !inQuarantineLong;
                bool isLongSecondTicket = cascadaCycleLongFired && cascadaSecondChanceLongAvailable && !cascadaSecondChanceLongUsed 
                                         && !inQuarantineLong && (CurrentBar - cascadaLastExitBar >= CascadaSecondTicketCooldownBars);

                bool macroAlcista          = CascadaFiltroMacroEstricto ? (ema200[0] < midline) : (Close[0] > ema200[0]);
                bool precioEnZona          = Close[0] >= midline;
                bool pendienteRapido       = (cascadaConsecutiveSlopeBarsLong >= CascadaSlopeConfirmBars) && (normSlope > CascadaSlopeTriggerThreshold);
                
                // Pendiente LinReg sobre TEMA 9 usando CascadaTemaLinRegBars configurable (por defecto 3). Requiere estrictamente > +0.06
                int temaLookback = Math.Max(1, CascadaTemaLinRegBars);
                double tema9LinRegSlope    = CurrentBar >= temaLookback ? (tema9[0] - tema9[temaLookback]) / (double)temaLookback : 0.0;
                bool tema9SlopeAlcista     = CurrentBar >= temaLookback && (tema9LinRegSlope > 0.06);
                double ticksAfueraUpper    = (Close[0] - upperBig) / TickSize;

                // ANTI-REGRESO DE CLÍMAX ESTRATOSFERA (v4.2): Si el precio visitó > 30 ticks fuera, el ciclo queda vetado en la bajada
                if (ticksAfueraUpper > CascadaMaxOutsideTicks)
                {
                    cascadaClimaxUpperReached = true;
                }
                bool sobreextensionPermitida = (ticksAfueraUpper <= CascadaMaxOutsideTicks) && !cascadaClimaxUpperReached;

                // FILTRO ANTI-GANCHO EN SOBRECOMPRA (Módulo 1 v3.0 / v3.2):
                // Zona de exclusión simétrica de 20 ticks (10 ticks abajo y 10 ticks arriba del Swing High).
                // ¡Cascada veta el disparo largo para evitar estrellarse contra el techo o caer en falso rompimiento (Bull Trap)!
                int swingHighBarAgo = swing4.SwingHighBar(0, 1, 40);
                bool hookTechoBloqueaLargo = false;
                double swingHighPrice = 0.0;
                double distanciaAlTechoTicks = 0.0;

                if (swingHighBarAgo >= 0 && swingHighBarAgo <= 40)
                {
                    swingHighPrice = High[swingHighBarAgo];
                    double upperSmallAtSwing = keltnerSmall.Upper[swingHighBarAgo];

                    if (swingHighPrice >= upperSmallAtSwing)
                    {
                        distanciaAlTechoTicks = Math.Abs(Close[0] - swingHighPrice) / TickSize;
                        if (distanciaAlTechoTicks < CascadaAntiHookMinDistanceTicks)
                        {
                            hookTechoBloqueaLargo = true;
                        }
                    }
                }

                if ((isLongFirstTicket || isLongSecondTicket) && macroAlcista && precioEnZona && pendienteRapido && tema9SlopeAlcista && sobreextensionPermitida && !hookTechoBloqueaLargo)
                {
                    cascadaCycleLongFired = true;
                    if (isLongSecondTicket)
                    {
                        cascadaSecondChanceLongAvailable = false;
                        cascadaSecondChanceLongUsed = true;
                    }

                    // Verificamos si entró en sobreextensión exterior (>= 8 ticks fuera de Upper 3.5)
                    cascadaEnteredOutside = (ticksAfueraUpper >= CascadaOutsideThresholdTicks);

                    ExecuteAceEntry(AceType.As4_Cascada50, MarketPosition.Long, "Cascada50_Long");
                    PrintAndBuffer(string.Format("{0} - [CASCADA_VEGA v{10} | ¡PUM, ADIÓS! {7} LARGO DISPARADO] Entrada @ ~{1:F2} | Upper 1.75: {2:F2} | Midline: {3:F2} | Pendiente: +{4:F4} (2b) | TEMA9 LinReg({9}b): +{5:F4} > +0.06 (TEMA9: {6:F2}) | Afuera 3.5: {8:F1}tk. ¡Qué grosería de trade!",
                        Time[0], Close[0], upperSmall, midline, normSlope, tema9LinRegSlope, tema9[0], (isLongSecondTicket ? string.Format("2DO BOLETO QUIRÚRGICO ({0}b Cooldown)", CascadaSecondTicketCooldownBars) : "RÁPIDO"), ticksAfueraUpper, temaLookback, STRATEGY_VERSION));
                    CaptureCascadaSurferEntrySnapshot(MarketPosition.Long, isLongSecondTicket, normSlope, tema9LinRegSlope, ticksAfueraUpper);
                    return;
                }
                else
                {
                    // LOG FORENSE QUIRÚRGICO: Se activa SIEMPRE que la pendiente pase +0.1500 y la orden NO dispare
                    string motivo = "";
                    if (inQuarantineLong)
                        motivo = string.Format("Cuarentena de Saciedad activa hasta {0:HH:mm:ss} EST", cascadaQuarantineEndTime);
                    else if (!isLongFirstTicket && !isLongSecondTicket)
                    {
                        if (cascadaCycleLongFired && !cascadaSecondChanceLongAvailable)
                            motivo = "Ciclo Largo agotado (esperando reseteo en Línea Media)";
                        else if (cascadaSecondChanceLongUsed)
                            motivo = "2do Boleto ya utilizado en este ciclo";
                        else if (CurrentBar - cascadaLastExitBar < CascadaSecondTicketCooldownBars)
                            motivo = string.Format("2do Boleto en enfriamiento ({0}/{1} barras)", CurrentBar - cascadaLastExitBar, CascadaSecondTicketCooldownBars);
                    }
                    else if (!macroAlcista)
                    {
                        if (CascadaFiltroMacroEstricto)
                            motivo = string.Format("Macro no alineada: EMA200 ({0:F2}) >= Midline ({1:F2}) [Filtro Estricto]", ema200[0], midline);
                        else
                            motivo = string.Format("Precio ({0:F2}) <= EMA200 ({1:F2}) (Precio debe estar sobre EMA200)", Close[0], ema200[0]);
                    }
                    else if (!precioEnZona)
                        motivo = string.Format("Precio ({0:F2}) < Midline ({1:F2}) (Precio debe estar sobre Línea Media)", Close[0], midline);
                    else if (cascadaConsecutiveSlopeBarsLong < CascadaSlopeConfirmBars)
                        motivo = string.Format("Barra {0} de pendiente (esperando confirmación barra {1})", cascadaConsecutiveSlopeBarsLong, CascadaSlopeConfirmBars);
                    else if (!sobreextensionPermitida)
                        motivo = cascadaClimaxUpperReached ? string.Format("Anti-Regreso Clímax Estratosfera Vetado ({0:F1}tk): Visitó estratosfera exterior y viene desinflándose", ticksAfueraUpper) : string.Format("Techo Exterior Vetado ({0:F1}tk > {1}tk máx)", ticksAfueraUpper, CascadaMaxOutsideTicks);
                    else if (hookTechoBloqueaLargo)
                        motivo = string.Format("Filtro Anti-Gancho Techo: Swing High en {0:F2} (hace {1}b en sobrecompra >= Upper 1.75). En zona de exclusión de 20tk (distancia: {2:F1}tk < {3}tk mín)", swingHighPrice, swingHighBarAgo, distanciaAlTechoTicks, CascadaAntiHookMinDistanceTicks);
                    else if (!pendienteRapido)
                        motivo = string.Format("Pendiente +{0:F4} insuficiente (Requiere > +{1:F4})", normSlope, CascadaSlopeTriggerThreshold);
                    else if (!tema9SlopeAlcista)
                        motivo = string.Format("TEMA 9 LinReg({2}b): {0:F4} <= 0.06 (Requiere > +0.06 estrictamente, TEMA9: {1:F2})", tema9LinRegSlope, tema9[0], temaLookback);

                    Print(string.Format("{0} - [CASCADA DIAGNÓSTICO | LARGO CONTENIDO] Pendiente: +{1:F4} ({2}b) | {3}",
                        Time[0], normSlope, cascadaConsecutiveSlopeBarsLong, motivo));
                }
            }
        }

        #endregion

        #region Ejecución y Gestión de Salidas Escalonadas

        private int GetRiskAdjustedContracts()
        {
            int targetContracts = Contracts; // Configurado por defecto (3 contratos)

            // REGLA DE PROTECCIÓN TRAS PÉRDIDA: Si la última operación cerrada fue perdedora (Strike activo),
            // se desescala obligatoriamente a 1 contrato para evitar que una mala racha dañe la cuenta.
            if (consecutiveLosses > 0)
            {
                targetContracts = 1;
            }

            if (UseDailyManagement && !isDailyLocked && currentDailyFloor > 0)
            {
                double allowedLossDollars = dailyRealizedPnL - currentDailyFloor;
                double tickDollarVal = TickSize * Instrument.MasterInstrument.PointValue;

                // Si el PnL ya cayó en o por debajo del piso protegido:
                if (allowedLossDollars <= 0)
                {
                    Print(string.Format("{0} - [PAS | PISO ALCANZADO] PnL actual (${1:F2}) en o por debajo del Piso (+${2:F2} USD). No se abren nuevas posiciones.",
                        Time[0], dailyRealizedPnL, currentDailyFloor));
                    return 0;
                }

                // REGLA SUPREMA DEL MODO DULCE (v11.3): En Escalón 3 (Modo Dulce $900+),
                // el piso de $900 es SAGRADO. Para abrir un trade nuevo dentro del Modo Dulce,
                // el margen por encima del piso DEBE permitir al menos 12 ticks de SL saludable ($150 ES / $15 MES).
                // Si sobra menos de $150 (ej. $45 USD en $945), NO se abre la posición para blindar el botín.
                if (currentDailyTier >= 3)
                {
                    int minSweetTicks = 12; // 12 ticks = $150 ES / $15 MES
                    double minSweetDollars = minSweetTicks * tickDollarVal;

                    if (allowedLossDollars < minSweetDollars)
                    {
                        Print(string.Format("{0} - [ESCUDO MODO DULCE BLINDADO v11.3] Margen disponible (${1:F2} USD) insuficiente para 12 ticks de respiro (${2:F2} USD) sin violar el Piso Sagrado (+${3:F2} USD). Entrada bloqueada para blindar la gloria.",
                            Time[0], allowedLossDollars, minSweetDollars, currentDailyFloor));
                        return 0;
                    }
                }

                // REGLA DE ORO DE ESCALONES 1 Y 2 (v11.3):
                // En Escalón 1 ($400-$599, Piso $250) y Escalón 2 ($600-$899, Piso $500),
                // se permite SIEMPRE operar con 1 contrato protegido mientras estemos por encima del piso,
                // para que la estrategia pueda dar el salto al siguiente escalón o al Modo Dulce sin trabas.
                if (currentDailyTier == 1 || currentDailyTier == 2)
                {
                    return 1;
                }

                // Para Modo Dulce holgado (>= 3 con margen amplio): Permitimos multicontrato si hay margen holgado (mínimo 14 ticks por contrato)
                int minMulticontractTicks = 14;

                for (int qty = targetContracts; qty >= 2; qty--)
                {
                    double dollarsPerTick = qty * tickDollarVal;
                    int maxTicksForQty = (int)Math.Floor(allowedLossDollars / dollarsPerTick);

                    if (maxTicksForQty >= minMulticontractTicks)
                    {
                        if (qty < targetContracts)
                        {
                            Print(string.Format("{0} - [PAS | DESESCALADO DINÁMICO] Margen: ${1:F2} USD. Posición ajustada a {2} contratos ({3} ticks de respiro).",
                                Time[0], allowedLossDollars, qty, maxTicksForQty));
                        }
                        return qty;
                    }
                }

                // Si estamos en Modo Dulce con margen >= 12 ticks pero < multicontrato, operamos con 1 contrato:
                Print(string.Format("{0} - [PAS | DESESCALADO A 1 CONTRATO] Margen disponible: ${1:F2} USD. Posición ajustada a 1 contrato para seguir operando sin romper piso (+${2:F2}).",
                    Time[0], allowedLossDollars, currentDailyFloor));
                return 1;
            }

            return targetContracts;
        }

        private void ExecuteAceEntry(AceType ace, MarketPosition pos, string signalName)
        {
            currentAce = ace;
            entryBarGlobal = CurrentBar;
            lastCascadaDirection = (pos == MarketPosition.Long) ? 1 : -1;
            entryPriceGlobal = Close[0];
            highestPriceSinceEntry = Close[0];
            lowestPriceSinceEntry  = Close[0];

            // Iniciar captura aislada de log y metadatos base para esta campaña (solo lectura)
            if (journalExporter != null) journalExporter.BeginCampaignCapture();
            activeCampaignGlobalBeFired  = false;
            activeCampaignIsSecondTicket = false;
            activeCampaignDirection      = (pos == MarketPosition.Short) ? "SHORT" : "LONG";
            activeCampaignSetupName      = (ace == AceType.As3_Ratchet) ? "Ratchet"
                                         : (ace == AceType.As4_Cascada50) ? "Cascada"
                                         : (ace == AceType.As5_ExtremoExtremo) ? "Extremo"
                                         : (ace == AceType.As1_Zona1_100Bar) ? "Z1-100Bar"
                                         : (ace == AceType.As2_SOBB) ? "SOBB" : "General";

            // Sincronizamos pisos y PnL inmediatamente antes de calcular el SL
            UpdateDailyPnLAndFloors();

            // DESESCALADO DINÁMICO DE CONTRATOS (Position Sizing Institucional)
            int entryContracts = GetRiskAdjustedContracts();
            if (entryContracts <= 0)
            {
                Print(string.Format("{0} - [PAS | ENTRADA DESCARTADA] Margen disponible insuficiente para arriesgar sin violar el piso garantizado (+${1:F2} USD).",
                    Time[0], currentDailyFloor));
                return;
            }

            // SOBB, CASCADA y EXTREMO A EXTREMO operan estrictamente con 1 solo contrato
            if (ace == AceType.As2_SOBB || ace == AceType.As4_Cascada50 || ace == AceType.As5_ExtremoExtremo)
            {
                entryContracts = 1;
            }

            if (ace == AceType.As4_Cascada50)
            {
                cascadaTradesToday++;
                Print(string.Format("{0} - [PAS - Cascada | SURFER MONOCONTRATO] Disparo #{1} de Cascada asignado a 1 contrato para surfear rally con respiro.",
                    Time[0], cascadaTradesToday));
            }

            activeTradeContracts = entryContracts;

            sobbLevel1Achieved = false;
            sobbLevel2Achieved = false;
            sobbLevel3ChokeActive = false;

            z1C1Achieved = false;
            z1C2Achieved = false;
            z1ChokeActive = false;

            ratchetPisoConquistado = 0;
            ratchetChokeActive = false;
            ratchetC1Exited = false;
            ratchetC2Exited = false;
            ratchetGlobalBeActivated = false;
            ratchetCajeroTpPrice = 0.0;
            ratchetCurrentStopPrice = 0.0;
            extremoCurrentStopPrice = 0.0;
            extremoBeActivated = false;
            extremoBeArmedBar = -1;
            extremoChokeActive = false;
            if (ace == AceType.As3_Ratchet)
            {
                ratchetEntryQty = entryContracts;
            }
            else
            {
                ratchetEntryQty = 0;
                ratchetStartingZone = 0;
            }

            cascadaC1Achieved = false;
            cascadaC2Achieved = false;
            cascadaChokeActive = false;
            isCascadaLockActive = false;
            if (ace != AceType.As4_Cascada50)
            {
                cascadaEnteredOutside = false;
                cascadaOutsideInitialSl = 0.0;
            }

            trancaActive = false;
            trancaPrice = 0.0;
            trancaBonusPrice = 0.0;
            trancaMilestoneLevel = 0.0;
            trancaArmedBar = -1;

            isClimaxRatchetActive = false;
            climaxPeakPrice = 0.0;

            // Stop Loss inicial físico en el DOM
            double initialSlPrice = 0.0;
            if (pos == MarketPosition.Long)
            {
                if (ace == AceType.As1_Zona1_100Bar)
                {
                    // Z1-100Bar: SL en Línea Media, pero con TOPE MÁXIMO de seguridad de 14 ticks (R:R saludable 1:1 vs TP 16 ticks)
                    double naturalSl = keltnerBig.Midline[0] - (SlOffsetTicks * TickSize);
                    double maxSafeSl = Close[0] - (14 * TickSize);
                    initialSlPrice = Math.Max(naturalSl, maxSafeSl);

                    // REGLA DE ORO INSTITUCIONAL: Targets pasivos LÍMITE en el libro para eliminar slippage
                    double tp1Price = Instrument.MasterInstrument.RoundToTickSize(Close[0] + (Zone1Tp1Ticks * TickSize));
                    double tp2Price = Instrument.MasterInstrument.RoundToTickSize(Close[0] + (Zone1Tp2Ticks * TickSize));
                    if (activeTradeContracts >= 3)
                    {
                        ExitLongLimit(1, tp1Price, "Z1_C1_Tp8", "Z1-100Bar_Long");
                        ExitLongLimit(1, tp2Price, "Z1_C2_Tp16", "Z1-100Bar_Long");
                    }
                    else if (activeTradeContracts == 2)
                    {
                        ExitLongLimit(1, tp1Price, "Z1_C1_Tp8", "Z1-100Bar_Long");
                    }
                    Print(string.Format("{0} - [PAS - Z1-100B | TARGETS LÍMITE COLOCADOS] C1 (+{1}tk): {2:F2} | C2 (+{3}tk): {4:F2} | Posición activa: {5} contrato(s)",
                        Time[0], Zone1Tp1Ticks, tp1Price, Zone1Tp2Ticks, tp2Price, activeTradeContracts));
                }
                else if (ace == AceType.As2_SOBB)
                {
                    // SOBB MONOCONTRATO: SL Estructural con Oxígeno en Banda Pequeña Lower 1.75 con tope de seguridad (24 ticks = -$300 máx)
                    double naturalSl = keltnerSmall.Lower[0] - (2 * TickSize);
                    double maxSafeSl = Close[0] - (SobbMaxSlTicks * TickSize);
                    initialSlPrice = Math.Max(naturalSl, maxSafeSl);
                    Print(string.Format("{0} - [PAS - SOBB | SL ESTRUCTURAL CON OXÍGENO] Entrada Long @ {1:F2} | SL en Lower 1.75: {2:F2} ({3:F1} ticks de respiro). Cero asfixia.",
                        Time[0], Close[0], initialSlPrice, (Close[0] - initialSlPrice) / TickSize));
                }
                else if (ace == AceType.As4_Cascada50)
                {
                    // CASCADA SURFER v14.2: SL Inicial en Línea Media hasta que la barra esté COMPLETAMENTE AFUERA de la Banda Grande 3.5
                    cascadaReachedOutsideBigBand = (Low[0] > keltnerBig.Upper[0]);
                    double naturalSl = keltnerBig.Midline[0] - (2 * TickSize);
                    double maxSafeSl = Close[0] - (CascadaMaxSlTicks * TickSize);
                    initialSlPrice = Math.Max(naturalSl, maxSafeSl);
                    isCascadaLockActive = false;
                    Print(string.Format("{0} - [PAS v14.2 - Cascada | SURFER MONOCONTRATO] Entrada Long @ {1:F2} | SL Inicial: Línea Media ({2:F2} | {3:F1} ticks de respiro | Tope {4}tk = -${5:F2}). Trailing Banda 1.75 se activará con barra flotando afuera de Upper 3.5 ({6:F2}).",
                        Time[0], Close[0], initialSlPrice, (Close[0] - initialSlPrice) / TickSize, CascadaMaxSlTicks, (CascadaMaxSlTicks * TickSize * Instrument.MasterInstrument.PointValue), keltnerBig.Upper[0]));
                }
                else if (ace == AceType.As3_Ratchet)
                {
                    // Ratchet v3.0 Long:
                    // Si nació en Modo Cohete (arriba de Upper 1.75), el SL inicial de resguardo es la Línea Media Keltner
                    if (ratchetStartingZone == 2)
                    {
                        double naturalSl = keltnerBig.Midline[0] - (2 * TickSize);
                        double maxSafeSl = Close[0] - (RatchetMaxSlTicks * TickSize);
                        initialSlPrice = Math.Max(naturalSl, maxSafeSl);
                    }
                    else
                    {
                        // SL inicial fijo bajo el Swing Low confirmado (o detrás de Midline si v9.1 Zona Media está activo)
                        double baseSl = ratchetInitialSlPrice;
                        if (ratchetStartingZone == 1 && RatchetUseMidlineSlInMiddleZone)
                            baseSl = Math.Max(baseSl, keltnerBig.Midline[0] - (3 * TickSize));
                        double maxSafeSl = Close[0] - (RatchetMaxSlTicks * TickSize);
                        initialSlPrice = Math.Max(baseSl, maxSafeSl);
                    }
                    Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SL INICIAL FIJADO] Zona: {6} | Entrada Long @ {1:F2} | SL en {2:F2} ({3:F1} ticks de riesgo | Tope máx {4}tk = -${5:F2} USD). Trailing Estructural por Pisos de Cemento armado.",
                        Time[0], Close[0], initialSlPrice, (Close[0] - initialSlPrice) / TickSize, RatchetMaxSlTicks, (RatchetMaxSlTicks * TickSize * Instrument.MasterInstrument.PointValue * activeTradeContracts),
                        ratchetStartingZone == 2 ? "Modo Cohete (> Upper 1.75, SL Línea Media)" : (ratchetStartingZone == 1 ? "Zona Media (Midline a Azul, SL Swing)" : "Zona Baja (SL Swing)")));
                }
                else if (ace == AceType.As5_ExtremoExtremo)
                {
                    if (ExtremoMaxSlTicks > 0)
                        initialSlPrice = Math.Max(extremoInitialSlPrice, Close[0] - (ExtremoMaxSlTicks * TickSize));
                    else
                        initialSlPrice = extremoInitialSlPrice;
                }
                else
                    initialSlPrice = keltnerSmall.Lower[0] - (1 * TickSize);

                initialSlPrice = Instrument.MasterInstrument.RoundToTickSize(Math.Min(initialSlPrice, Close[0] - (MinSafetySlTicks * TickSize)));

                // ESCUDO DIARIO BLINDADO EN DOM (v13.2): En Modo Dulce (Tier >= 3), el piso manda sobre el SL. En Tier 1 y 2 se permite SL natural.
                if (UseDailyManagement && !isDailyLocked && currentDailyTier >= 3 && currentDailyFloor > 0 && dailyRealizedPnL > currentDailyFloor)
                {
                    double allowedLossDollars = dailyRealizedPnL - currentDailyFloor;
                    double tickDollarVal = TickSize * Instrument.MasterInstrument.PointValue;
                    double totalDollarPerTick = activeTradeContracts * tickDollarVal;
                    if (totalDollarPerTick > 0)
                    {
                        int maxTicksAllowedByFloor = (int)Math.Floor(allowedLossDollars / totalDollarPerTick);
                        double floorSlPrice = Instrument.MasterInstrument.RoundToTickSize(Close[0] - (maxTicksAllowedByFloor * TickSize));
                        if (floorSlPrice > initialSlPrice)
                        {
                            initialSlPrice = floorSlPrice;
                            Print(string.Format("{0} - [ESCUDO PISO ACTIVO] Piso de +${1:F2} USD limita pérdida a {2} ticks ({3} contrato(s)). SL Ceñido en {4:F2} colocado en DOM.",
                                Time[0], currentDailyFloor, maxTicksAllowedByFloor, activeTradeContracts, initialSlPrice));
                        }
                    }
                }

                if (ace == AceType.As3_Ratchet)
                {
                    ratchetCurrentStopPrice = initialSlPrice;

                    if (ratchetEntryQty == 1)
                    {
                        string c1Sig = signalName + "_C1";
                        if (RatchetC1TpAtBand175)
                        {
                            ratchetCajeroTpPrice = Math.Max(Close[0] + TickSize, Instrument.MasterInstrument.RoundToTickSize(keltnerSmall.Upper[0]));
                            if (RatchetUseBrokerStopOrder)
                                SetStopLoss(c1Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                            ExitLongLimit(1, ratchetCajeroTpPrice, "Exit_Ratchet_C1_Band175", c1Sig);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 1 CONTRATO (BANDA AZUL 1.75)] Stop Broker: {2:F2} | TP Banda 1.75 ({3:F2})",
                                Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice, ratchetCajeroTpPrice));
                        }
                        else
                        {
                            ratchetCajeroTpPrice = Instrument.MasterInstrument.RoundToTickSize(Close[0] + (RatchetCajeroTargetTicks * TickSize));
                            if (RatchetUseBrokerStopOrder)
                                SetStopLoss(c1Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                            SetProfitTarget(c1Sig, CalculationMode.Ticks, RatchetCajeroTargetTicks);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 1 CONTRATO (CAJERO SOLITARIO OCO)] Stop Broker: {2:F2} | Profit Target (+{3}tk ~ {4:F2})",
                                Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice, RatchetCajeroTargetTicks, ratchetCajeroTpPrice));
                        }
                        EnterLong(1, c1Sig);
                    }
                    else if (ratchetEntryQty == 2)
                    {
                        string c1Sig = signalName + "_C1";
                        string c2Sig = signalName + "_C2";
                        if (RatchetC1TpAtBand175)
                        {
                            ratchetCajeroTpPrice = Math.Max(Close[0] + TickSize, Instrument.MasterInstrument.RoundToTickSize(keltnerSmall.Upper[0]));
                            if (RatchetUseBrokerStopOrder)
                            {
                                SetStopLoss(c1Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                                SetStopLoss(c2Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                            }
                            ExitLongLimit(1, ratchetCajeroTpPrice, "Exit_Ratchet_C1_Band175", c1Sig);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 2 CONTRATOS (C1 BANDA AZUL 1.75 + C2 BANDA 3.5)] Stop Broker: {2:F2} | TP C1 Banda 1.75 ({3:F2})",
                                Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice, ratchetCajeroTpPrice));
                        }
                        else
                        {
                            ratchetCajeroTpPrice = Instrument.MasterInstrument.RoundToTickSize(Close[0] + (RatchetCajeroTargetTicks * TickSize));
                            if (RatchetUseBrokerStopOrder)
                            {
                                SetStopLoss(c1Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                                SetStopLoss(c2Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                            }
                            SetProfitTarget(c1Sig, CalculationMode.Ticks, RatchetCajeroTargetTicks);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 2 CONTRATOS (CAJERO OCO + BANDA 3.5)] Stop Broker: {2:F2} | TP C1 (+{3}tk ~ {4:F2})",
                                Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice, RatchetCajeroTargetTicks, ratchetCajeroTpPrice));
                        }
                        EnterLong(1, c1Sig);
                        EnterLong(1, c2Sig);
                    }
                    else if (RatchetModern3ContractsMode)
                    {
                        string c1Sig = signalName + "_C1";
                        string c2Sig = signalName + "_C2";
                        string c3Sig = signalName + "_C3";
                        if (RatchetC1TpAtBand175)
                        {
                            ratchetCajeroTpPrice = Math.Max(Close[0] + TickSize, Instrument.MasterInstrument.RoundToTickSize(keltnerSmall.Upper[0]));
                            if (RatchetUseBrokerStopOrder)
                            {
                                SetStopLoss(c1Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                                SetStopLoss(c2Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                                SetStopLoss(c3Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                            }
                            ExitLongLimit(1, ratchetCajeroTpPrice, "Exit_Ratchet_C1_Band175", c1Sig);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 3 CONTRATOS MODERNO (C1 1.75 + C2 3.5 + C3 CHOKE)] Stop Broker: {2:F2} | TP C1 Banda 1.75 ({3:F2})",
                                Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice, ratchetCajeroTpPrice));
                        }
                        else
                        {
                            ratchetCajeroTpPrice = Instrument.MasterInstrument.RoundToTickSize(Close[0] + (RatchetCajeroTargetTicks * TickSize));
                            if (RatchetUseBrokerStopOrder)
                            {
                                SetStopLoss(c1Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                                SetStopLoss(c2Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                                SetStopLoss(c3Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                            }
                            SetProfitTarget(c1Sig, CalculationMode.Ticks, RatchetCajeroTargetTicks);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 3 CONTRATOS MODERNO (CAJERO OCO + 3.5 + CHOKE)] Stop Broker: {2:F2} | TP C1 (+{3}tk ~ {4:F2})",
                                Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice, RatchetCajeroTargetTicks, ratchetCajeroTpPrice));
                        }
                        EnterLong(1, c1Sig);
                        EnterLong(1, c2Sig);
                        EnterLong(1, c3Sig);
                    }
                    else
                    {
                        if (RatchetUseBrokerStopOrder)
                            SetStopLoss(signalName, CalculationMode.Price, ratchetCurrentStopPrice, false);
                        Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 3 CONTRATOS (ESCUADRÓN COMPLETO)] Stop Broker: {2:F2}",
                            Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice));
                        EnterLong(activeTradeContracts, signalName);
                    }
                }
                else if (ace == AceType.As5_ExtremoExtremo)
                {
                    extremoCurrentStopPrice = initialSlPrice;
                    SetStopLoss(signalName, CalculationMode.Price, extremoCurrentStopPrice, false);
                    if (ExtremoTargetMode != ExtremoTargetModeEnum.Banda35_Choke4tk)
                    {
                        double rawTarget = (ExtremoTargetMode == ExtremoTargetModeEnum.Banda175Opuesta)
                            ? keltnerSmall.Upper[0]
                            : (keltnerBig.Upper[0] + (ExtremoTargetOffsetTicks * TickSize));
                        double initTarget = Math.Max(Close[0] + TickSize, Instrument.MasterInstrument.RoundToTickSize(rawTarget));
                        string exitSig = (ExtremoTargetMode == ExtremoTargetModeEnum.Banda175Opuesta) ? "Exit_Extremo_Band175" : "Exit_Extremo_Band35";
                        ExitLongLimit(1, initTarget, exitSig, signalName);
                    }
                    EnterLong(1, signalName);
                }
                else
                {
                    EnterLong(activeTradeContracts, signalName);
                }
            }
            else // Short
            {
                if (ace == AceType.As1_Zona1_100Bar)
                {
                    // Z1-100Bar: SL en Línea Media, pero con TOPE MÁXIMO de seguridad de 14 ticks (R:R saludable 1:1 vs TP 16 ticks)
                    double naturalSl = keltnerBig.Midline[0] + (SlOffsetTicks * TickSize);
                    double maxSafeSl = Close[0] + (14 * TickSize);
                    initialSlPrice = Math.Min(naturalSl, maxSafeSl);

                    // REGLA DE ORO INSTITUCIONAL: Targets pasivos LÍMITE en el libro para eliminar slippage
                    double tp1Price = Instrument.MasterInstrument.RoundToTickSize(Close[0] - (Zone1Tp1Ticks * TickSize));
                    double tp2Price = Instrument.MasterInstrument.RoundToTickSize(Close[0] - (Zone1Tp2Ticks * TickSize));
                    if (activeTradeContracts >= 3)
                    {
                        ExitShortLimit(1, tp1Price, "Z1_C1_Tp8", "Z1-100Bar_Short");
                        ExitShortLimit(1, tp2Price, "Z1_C2_Tp16", "Z1-100Bar_Short");
                    }
                    else if (activeTradeContracts == 2)
                    {
                        ExitShortLimit(1, tp1Price, "Z1_C1_Tp8", "Z1-100Bar_Short");
                    }
                    Print(string.Format("{0} - [PAS - Z1-100B | TARGETS LÍMITE COLOCADOS] C1 (-{1}tk): {2:F2} | C2 (-{3}tk): {4:F2} | Posición activa: {5} contrato(s)",
                        Time[0], Zone1Tp1Ticks, tp1Price, Zone1Tp2Ticks, tp2Price, activeTradeContracts));
                }
                else if (ace == AceType.As2_SOBB)
                {
                    // SOBB MONOCONTRATO: SL Estructural con Oxígeno en Banda Pequeña Upper 1.75 con tope de seguridad (24 ticks = -$300 máx)
                    double naturalSl = keltnerSmall.Upper[0] + (2 * TickSize);
                    double maxSafeSl = Close[0] + (SobbMaxSlTicks * TickSize);
                    initialSlPrice = Math.Min(naturalSl, maxSafeSl);
                    Print(string.Format("{0} - [PAS - SOBB | SL ESTRUCTURAL CON OXÍGENO] Entrada Short @ {1:F2} | SL en Upper 1.75: {2:F2} ({3:F1} ticks de respiro). Cero asfixia.",
                        Time[0], Close[0], initialSlPrice, (initialSlPrice - Close[0]) / TickSize));
                }
                else if (ace == AceType.As4_Cascada50)
                {
                    // CASCADA SURFER v14.2: SL Inicial en Línea Media hasta que la barra esté COMPLETAMENTE AFUERA de la Banda Grande 3.5
                    cascadaReachedOutsideBigBand = (High[0] < keltnerBig.Lower[0]);
                    double naturalSl = keltnerBig.Midline[0] + (2 * TickSize);
                    double maxSafeSl = Close[0] + (CascadaMaxSlTicks * TickSize);
                    initialSlPrice = Math.Min(naturalSl, maxSafeSl);
                    isCascadaLockActive = false;
                    Print(string.Format("{0} - [PAS v14.2 - Cascada | SURFER MONOCONTRATO] Entrada Short @ {1:F2} | SL Inicial: Línea Media ({2:F2} | {3:F1} ticks de respiro | Tope {4}tk = -${5:F2}). Trailing Banda 1.75 se activará con barra flotando afuera de Lower 3.5 ({6:F2}).",
                        Time[0], Close[0], initialSlPrice, (initialSlPrice - Close[0]) / TickSize, CascadaMaxSlTicks, (CascadaMaxSlTicks * TickSize * Instrument.MasterInstrument.PointValue), keltnerBig.Lower[0]));
                }
                else if (ace == AceType.As3_Ratchet)
                {
                    // Ratchet v7.0 Short:
                    // Si nació en Modo Cohete Bajista (por debajo de Lower 1.75), el SL inicial de resguardo es la Línea Media Keltner
                    if (ratchetStartingZone == 2)
                    {
                        double naturalSl = keltnerBig.Midline[0] + (2 * TickSize);
                        double maxSafeSl = Close[0] + (RatchetMaxSlTicks * TickSize);
                        initialSlPrice = Math.Min(naturalSl, maxSafeSl);
                    }
                    else
                    {
                        // SL inicial fijo sobre el Swing High confirmado (o detrás de Midline si v9.1 Zona Media está activo)
                        double baseSl = ratchetInitialSlPrice;
                        if (ratchetStartingZone == 1 && RatchetUseMidlineSlInMiddleZone)
                            baseSl = Math.Min(baseSl, keltnerBig.Midline[0] + (3 * TickSize));
                        double maxSafeSl = Close[0] + (RatchetMaxSlTicks * TickSize);
                        initialSlPrice = Math.Min(baseSl, maxSafeSl);
                    }
                    Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SL INICIAL FIJADO SHORT] Zona: {6} | Entrada Short @ {1:F2} | SL en {2:F2} ({3:F1} ticks de riesgo | Tope máx {4}tk = -${5:F2} USD). Trailing Estructural por Techos de Cemento armado.",
                        Time[0], Close[0], initialSlPrice, (initialSlPrice - Close[0]) / TickSize, RatchetMaxSlTicks, (RatchetMaxSlTicks * TickSize * Instrument.MasterInstrument.PointValue * activeTradeContracts),
                        ratchetStartingZone == 2 ? "Modo Cohete Bajista (< Lower 1.75, SL Línea Media)" : (ratchetStartingZone == 1 ? "Zona Media (Midline a Azul, SL Swing)" : "Zona Alta (SL Swing)")));
                }
                else if (ace == AceType.As5_ExtremoExtremo)
                {
                    if (ExtremoMaxSlTicks > 0)
                        initialSlPrice = Math.Min(extremoInitialSlPrice, Close[0] + (ExtremoMaxSlTicks * TickSize));
                    else
                        initialSlPrice = extremoInitialSlPrice;
                }
                else
                    initialSlPrice = keltnerSmall.Upper[0] + (1 * TickSize);

                initialSlPrice = Instrument.MasterInstrument.RoundToTickSize(Math.Max(initialSlPrice, Close[0] + (MinSafetySlTicks * TickSize)));

                // ESCUDO DIARIO BLINDADO EN DOM (v13.2): En Modo Dulce (Tier >= 3), el piso manda sobre el SL. En Tier 1 y 2 se permite SL natural.
                if (UseDailyManagement && !isDailyLocked && currentDailyTier >= 3 && currentDailyFloor > 0 && dailyRealizedPnL > currentDailyFloor)
                {
                    double allowedLossDollars = dailyRealizedPnL - currentDailyFloor;
                    double tickDollarVal = TickSize * Instrument.MasterInstrument.PointValue;
                    double totalDollarPerTick = activeTradeContracts * tickDollarVal;
                    if (totalDollarPerTick > 0)
                    {
                        int maxTicksAllowedByFloor = (int)Math.Floor(allowedLossDollars / totalDollarPerTick);
                        double floorSlPrice = Instrument.MasterInstrument.RoundToTickSize(Close[0] + (maxTicksAllowedByFloor * TickSize));
                        if (floorSlPrice < initialSlPrice)
                        {
                            initialSlPrice = floorSlPrice;
                            Print(string.Format("{0} - [ESCUDO PISO ACTIVO] Piso de +${1:F2} USD limita pérdida a {2} ticks ({3} contrato(s)). SL Ceñido en {4:F2} colocado en DOM.",
                                Time[0], currentDailyFloor, maxTicksAllowedByFloor, activeTradeContracts, initialSlPrice));
                        }
                    }
                }

                if (ace == AceType.As3_Ratchet)
                {
                    ratchetCurrentStopPrice = initialSlPrice;

                    if (ratchetEntryQty == 1)
                    {
                        string c1Sig = signalName + "_C1";
                        if (RatchetC1TpAtBand175)
                        {
                            ratchetCajeroTpPrice = Math.Min(Close[0] - TickSize, Instrument.MasterInstrument.RoundToTickSize(keltnerSmall.Lower[0]));
                            if (RatchetUseBrokerStopOrder)
                                SetStopLoss(c1Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                            ExitShortLimit(1, ratchetCajeroTpPrice, "Exit_Ratchet_C1_Band175", c1Sig);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 1 CONTRATO (BANDA AZUL 1.75)] Stop Broker: {2:F2} | TP Banda 1.75 ({3:F2})",
                                Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice, ratchetCajeroTpPrice));
                        }
                        else
                        {
                            ratchetCajeroTpPrice = Instrument.MasterInstrument.RoundToTickSize(Close[0] - (RatchetCajeroTargetTicks * TickSize));
                            if (RatchetUseBrokerStopOrder)
                                SetStopLoss(c1Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                            SetProfitTarget(c1Sig, CalculationMode.Ticks, RatchetCajeroTargetTicks);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 1 CONTRATO (CAJERO SOLITARIO OCO)] Stop Broker: {2:F2} | Profit Target (-{3}tk ~ {4:F2})",
                                Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice, RatchetCajeroTargetTicks, ratchetCajeroTpPrice));
                        }
                        EnterShort(1, c1Sig);
                    }
                    else if (ratchetEntryQty == 2)
                    {
                        string c1Sig = signalName + "_C1";
                        string c2Sig = signalName + "_C2";
                        if (RatchetC1TpAtBand175)
                        {
                            ratchetCajeroTpPrice = Math.Min(Close[0] - TickSize, Instrument.MasterInstrument.RoundToTickSize(keltnerSmall.Lower[0]));
                            if (RatchetUseBrokerStopOrder)
                            {
                                SetStopLoss(c1Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                                SetStopLoss(c2Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                            }
                            ExitShortLimit(1, ratchetCajeroTpPrice, "Exit_Ratchet_C1_Band175", c1Sig);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 2 CONTRATOS (C1 BANDA AZUL 1.75 + C2 BANDA 3.5)] Stop Broker: {2:F2} | TP C1 Banda 1.75 ({3:F2})",
                                Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice, ratchetCajeroTpPrice));
                        }
                        else
                        {
                            ratchetCajeroTpPrice = Instrument.MasterInstrument.RoundToTickSize(Close[0] - (RatchetCajeroTargetTicks * TickSize));
                            if (RatchetUseBrokerStopOrder)
                            {
                                SetStopLoss(c1Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                                SetStopLoss(c2Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                            }
                            SetProfitTarget(c1Sig, CalculationMode.Ticks, RatchetCajeroTargetTicks);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 2 CONTRATOS (CAJERO OCO + BANDA 3.5)] Stop Broker: {2:F2} | TP C1 (-{3}tk ~ {4:F2})",
                                Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice, RatchetCajeroTargetTicks, ratchetCajeroTpPrice));
                        }
                        EnterShort(1, c1Sig);
                        EnterShort(1, c2Sig);
                    }
                    else if (RatchetModern3ContractsMode)
                    {
                        string c1Sig = signalName + "_C1";
                        string c2Sig = signalName + "_C2";
                        string c3Sig = signalName + "_C3";
                        if (RatchetC1TpAtBand175)
                        {
                            ratchetCajeroTpPrice = Math.Min(Close[0] - TickSize, Instrument.MasterInstrument.RoundToTickSize(keltnerSmall.Lower[0]));
                            if (RatchetUseBrokerStopOrder)
                            {
                                SetStopLoss(c1Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                                SetStopLoss(c2Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                                SetStopLoss(c3Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                            }
                            ExitShortLimit(1, ratchetCajeroTpPrice, "Exit_Ratchet_C1_Band175", c1Sig);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 3 CONTRATOS MODERNO SHORT (C1 1.75 + C2 3.5 + C3 CHOKE)] Stop Broker: {2:F2} | TP C1 Banda 1.75 ({3:F2})",
                                Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice, ratchetCajeroTpPrice));
                        }
                        else
                        {
                            ratchetCajeroTpPrice = Instrument.MasterInstrument.RoundToTickSize(Close[0] - (RatchetCajeroTargetTicks * TickSize));
                            if (RatchetUseBrokerStopOrder)
                            {
                                SetStopLoss(c1Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                                SetStopLoss(c2Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                                SetStopLoss(c3Sig, CalculationMode.Price, ratchetCurrentStopPrice, false);
                            }
                            SetProfitTarget(c1Sig, CalculationMode.Ticks, RatchetCajeroTargetTicks);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 3 CONTRATOS MODERNO SHORT (CAJERO OCO + 3.5 + CHOKE)] Stop Broker: {2:F2} | TP C1 (-{3}tk ~ {4:F2})",
                                Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice, RatchetCajeroTargetTicks, ratchetCajeroTpPrice));
                        }
                        EnterShort(1, c1Sig);
                        EnterShort(1, c2Sig);
                        EnterShort(1, c3Sig);
                    }
                    else
                    {
                        if (RatchetUseBrokerStopOrder)
                            SetStopLoss(signalName, CalculationMode.Price, ratchetCurrentStopPrice, false);
                        Print(string.Format("{0} - [CASCADA_VEGA v{1} | MODO 3 CONTRATOS (ESCUADRÓN COMPLETO)] Stop Broker: {2:F2}",
                            Time[0], STRATEGY_VERSION, ratchetCurrentStopPrice));
                        EnterShort(activeTradeContracts, signalName);
                    }
                }
                else if (ace == AceType.As5_ExtremoExtremo)
                {
                    extremoCurrentStopPrice = initialSlPrice;
                    SetStopLoss(signalName, CalculationMode.Price, extremoCurrentStopPrice, false);
                    if (ExtremoTargetMode != ExtremoTargetModeEnum.Banda35_Choke4tk)
                    {
                        double rawTarget = (ExtremoTargetMode == ExtremoTargetModeEnum.Banda175Opuesta)
                            ? keltnerSmall.Lower[0]
                            : (keltnerBig.Lower[0] - (ExtremoTargetOffsetTicks * TickSize));
                        double initTarget = Math.Min(Close[0] - TickSize, Instrument.MasterInstrument.RoundToTickSize(rawTarget));
                        string exitSig = (ExtremoTargetMode == ExtremoTargetModeEnum.Banda175Opuesta) ? "Exit_Extremo_Band175" : "Exit_Extremo_Band35";
                        ExitShortLimit(1, initTarget, exitSig, signalName);
                    }
                    EnterShort(1, signalName);
                }
                else
                {
                    EnterShort(activeTradeContracts, signalName);
                }
            }
        }

        // =========================================================================
        // HELPERS v9.0 PARA AS 3 RATCHET (STOP REAL BROKER, CAJERO Y BE GLOBAL)
        // =========================================================================
        private string GetRatchetActiveStopSignalName(MarketPosition pos)
        {
            string baseSig = (pos == MarketPosition.Long) ? "Ratchet_Long" : "Ratchet_Short";
            if (ratchetEntryQty == 1) return baseSig + "_C1";
            if (ratchetEntryQty == 2) return baseSig + "_C2";
            return baseSig;
        }

        private bool UpdateRatchetBrokerStop(MarketPosition pos, string signalName)
        {
            if (ratchetCurrentStopPrice <= 0) return false;
            string baseSig = (pos == MarketPosition.Long) ? "Ratchet_Long" : "Ratchet_Short";
            bool multiLeg = (ratchetEntryQty == 1 || ratchetEntryQty == 2 || (ratchetEntryQty >= 3 && RatchetModern3ContractsMode));

            if (pos == MarketPosition.Long)
            {
                if (Close[0] <= ratchetCurrentStopPrice)
                {
                    ExitLong(Position.Quantity, "Exit_Ratchet_SlReal", "");
                    if (!ratchetGlobalBeActivated)
                    {
                        ratchetLongCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                        ratchetShortCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                    }
                    Print(string.Format("{0} - [CASCADA_VEGA v{1} | STOP REAL EJECUTADO LONG] Cierre ({2:F2}) <= Stop Activo ({3:F2}).",
                        Time[0], STRATEGY_VERSION, Close[0], ratchetCurrentStopPrice));
                    return true;
                }
                if (RatchetUseBrokerStopOrder)
                {
                    if (!multiLeg)
                    {
                        SetStopLoss(signalName, CalculationMode.Price, ratchetCurrentStopPrice, false);
                    }
                    else
                    {
                        if (!ratchetC1Exited)
                            SetStopLoss(baseSig + "_C1", CalculationMode.Price, ratchetCurrentStopPrice, false);
                        if (ratchetEntryQty >= 2 && !ratchetC2Exited)
                            SetStopLoss(baseSig + "_C2", CalculationMode.Price, ratchetCurrentStopPrice, false);
                        if (ratchetEntryQty >= 3)
                            SetStopLoss(baseSig + "_C3", CalculationMode.Price, ratchetCurrentStopPrice, false);
                    }
                }
            }
            else if (pos == MarketPosition.Short)
            {
                if (Close[0] >= ratchetCurrentStopPrice)
                {
                    ExitShort(Position.Quantity, "Exit_Ratchet_SlReal", "");
                    if (!ratchetGlobalBeActivated)
                    {
                        ratchetLongCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                        ratchetShortCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                    }
                    Print(string.Format("{0} - [CASCADA_VEGA v{1} | STOP REAL EJECUTADO SHORT] Cierre ({2:F2}) >= Stop Activo ({3:F2}).",
                        Time[0], STRATEGY_VERSION, Close[0], ratchetCurrentStopPrice));
                    return true;
                }
                if (RatchetUseBrokerStopOrder)
                {
                    if (!multiLeg)
                    {
                        SetStopLoss(signalName, CalculationMode.Price, ratchetCurrentStopPrice, false);
                    }
                    else
                    {
                        if (!ratchetC1Exited)
                            SetStopLoss(baseSig + "_C1", CalculationMode.Price, ratchetCurrentStopPrice, false);
                        if (ratchetEntryQty >= 2 && !ratchetC2Exited)
                            SetStopLoss(baseSig + "_C2", CalculationMode.Price, ratchetCurrentStopPrice, false);
                        if (ratchetEntryQty >= 3)
                            SetStopLoss(baseSig + "_C3", CalculationMode.Price, ratchetCurrentStopPrice, false);
                    }
                }
            }
            return false;
        }

        private bool ActivateRatchetGlobalBreakEven(MarketPosition pos, double entryPrice, double c1GainTicks, int remainingQty, string signalName)
        {
            if (!RatchetGlobalBeEnabled || ratchetGlobalBeActivated || remainingQty <= 0)
                return false;

            ratchetGlobalBeActivated = true;

            // Colchón de respiro detrás de la entrada que mantiene el trade completo en >= ~$0 netos
            double netC1Ticks = Math.Max(0.0, c1GainTicks - RatchetBeCommissionBufferTicks);
            int cushionTicks = Math.Min(RatchetBeMaxCushionTicks, (int)Math.Floor(netC1Ticks / remainingQty));
            double newBeSlPrice = (pos == MarketPosition.Long)
                ? Instrument.MasterInstrument.RoundToTickSize(entryPrice - (cushionTicks * TickSize))
                : Instrument.MasterInstrument.RoundToTickSize(entryPrice + (cushionTicks * TickSize));

            bool improved = (pos == MarketPosition.Long)
                ? (newBeSlPrice > ratchetCurrentStopPrice)
                : (newBeSlPrice < ratchetCurrentStopPrice);

            if (improved)
            {
                ratchetCurrentStopPrice = newBeSlPrice;
                activeCampaignGlobalBeFired = true;
                PrintAndBuffer(string.Format("{0} - [CASCADA_VEGA v{1} | BREAK-EVEN GLOBAL CON COLCHÓN ACTIVADO] C1 cobró +{2:F1}tk | Restan {3} cto(s) -> SL movido a {4:F2} (Colchón: {5}tk detrás de entrada {6:F2} = Riesgo neto $0).",
                    Time[0], STRATEGY_VERSION, c1GainTicks, remainingQty, ratchetCurrentStopPrice, cushionTicks, entryPrice));
                return UpdateRatchetBrokerStop(pos, signalName);
            }
            return false;
        }

        private bool SyncRatchetCajeroAndOrders(MarketPosition pos, double entryPrice, int currentQty, string signalName)
        {
            string baseSig = (pos == MarketPosition.Long) ? "Ratchet_Long" : "Ratchet_Short";
            bool multiLegSupportsBand175 = (ratchetEntryQty == 1 || ratchetEntryQty == 2 || (ratchetEntryQty >= 3 && RatchetModern3ContractsMode));

            // Si C1 apunta a Banda Azul 1.75, mantiene el Limit móvil y activa BE Global opcional por MFE (+18tk)
            if (RatchetC1TpAtBand175 && !ratchetC1Exited && multiLegSupportsBand175 && currentQty == ratchetEntryQty)
            {
                if (RatchetC1MfeBeEnabled && !ratchetGlobalBeActivated && currentQty >= 1)
                {
                    double mfeTicks = (pos == MarketPosition.Long)
                        ? ((highestPriceSinceEntry - entryPrice) / TickSize)
                        : ((entryPrice - lowestPriceSinceEntry) / TickSize);
                    if (mfeTicks >= RatchetCajeroTargetTicks)
                    {
                        // Como C1 aún no ha cobrado ganancia realizada, el BE protector para los contratos abiertos va exacto al precio de entrada (0tk colchón)
                        if (ActivateRatchetGlobalBreakEven(pos, entryPrice, 0.0, currentQty, signalName))
                            return true;
                    }
                }

                string c1Sig = baseSig + "_C1";
                double targetBand = Instrument.MasterInstrument.RoundToTickSize(
                    (pos == MarketPosition.Long) ? keltnerSmall.Upper[0] : keltnerSmall.Lower[0]);
                ratchetCajeroTpPrice = targetBand;

                if (pos == MarketPosition.Long)
                {
                    if (Close[0] >= targetBand)
                    {
                        ExitLong(1, "Exit_Ratchet_C1_Band175", c1Sig);
                        return true;
                    }
                    ExitLongLimit(1, targetBand, "Exit_Ratchet_C1_Band175", c1Sig);
                }
                else
                {
                    if (Close[0] <= targetBand)
                    {
                        ExitShort(1, "Exit_Ratchet_C1_Band175", c1Sig);
                        return true;
                    }
                    ExitShortLimit(1, targetBand, "Exit_Ratchet_C1_Band175", c1Sig);
                }
                return false;
            }

            // Detectar apenas C1 cobró su Target (Band 1.75 u OCO) para activar Break-Even Global con Colchón sobre C2/C3
            bool canActivateGlobalBe = (ratchetEntryQty == 2 || (ratchetEntryQty >= 3 && RatchetModern3ContractsMode));
            if (!ratchetC1Exited && canActivateGlobalBe && currentQty < ratchetEntryQty)
            {
                ratchetC1Exited = true;
                activeTradeContracts = currentQty;
                double c1GainTicks = RatchetC1TpAtBand175
                    ? Math.Max(RatchetCajeroTargetTicks, Math.Abs(((pos == MarketPosition.Long) ? High[0] : Low[0]) - entryPrice) / TickSize)
                    : RatchetCajeroTargetTicks;
                PrintAndBuffer(string.Format("{0} - [CASCADA_VEGA v{1} | EL CAJERO COBRÓ C1] +{2:F1}tk ejecutado. Contrato(s) restante(s): {3}.",
                    Time[0], STRATEGY_VERSION, c1GainTicks, currentQty));
                if (ActivateRatchetGlobalBreakEven(pos, entryPrice, c1GainTicks, currentQty, signalName))
                    return true;
            }
            return false;
        }

        private void ManageDynamicExits()
        {
            double entryPrice = Position.AveragePrice;
            int currentQty    = Position.Quantity;

            // =========================================================================
            // SALIDAS EN POSICIÓN LARGA
            // =========================================================================
            if (Position.MarketPosition == MarketPosition.Long)
            {
                double currentGainTicks = (High[0] - entryPrice) / TickSize;
                double currentGainDollars = currentGainTicks * (activeTradeContracts * Instrument.MasterInstrument.PointValue * TickSize);
                double peakGainTicks = (highestPriceSinceEntry - entryPrice) / TickSize;
                double peakGainDollars = peakGainTicks * (activeTradeContracts * Instrument.MasterInstrument.PointValue * TickSize);

                // =========================================================================
                // TRANCA DE ADAMANTIUM (GARRAS DE WOLVERINE & FILTRO ANTI-ASFIXIA) v11.0
                // 1. FILTRO ANTI-ASFIXIA: Si faltan menos de MinTrancaDistanceDollars ($125 ES / $12.5 MES)
                //    para la meta, la Tranca se APAGA para no asfixiar el trade por centavos.
                //    El trade corre libre con su gestión de As (Candado Cascada, TP2 SOBB, Zona 1, etc.).
                // 2. COLCHÓN DE CONQUISTA ADAMANTIUM: Para armarse, el mercado debe penetrar con fuerza
                //    superando el escalón por TrancaConquestBufferDollars ($35 ES / $3.5 MES).
                // 3. PISO BLINDADO GARANTIZADO: La Tranca se clava con TrancaCommissionBufferDollars ($15 ES / $1.5 MES),
                //    garantizando que al liquidar, la cuenta quede matemáticamente ADENTRO del nuevo escalón (>= $600 o $900).
                // 4. CERO AUTODISPARO: No evalúa el Low[0] de la vela donde se armó; solo evalúa retrocesos
                //    en velas posteriores o si el precio de cierre Close[0] perfora la tranca.
                // =========================================================================
                if (UseDailyManagement && UseTrancaUniversal && currentAce != AceType.As5_ExtremoExtremo && !(currentAce == AceType.As3_Ratchet && (ratchetEntryQty <= 2 || RatchetModern3ContractsMode)))
                {
                    double nextMilestone = 0.0;
                    int nextTierTarget = 0;

                    if (TrancaOnlyFromTier2)
                    {
                        // Pista libre en piso inicial: solo trancamos al tocar Escalón 2 ($600) o Modo Dulce ($900)
                        if (dailyRealizedPnL < DailyGoal_Piso2)
                        {
                            nextMilestone = DailyGoal_Piso2; // $600 ES (Escalón 2)
                            nextTierTarget = 2;
                        }
                        else if (dailyRealizedPnL < DailyGoal_Piso3)
                        {
                            nextMilestone = DailyGoal_Piso3; // $900 ES (Modo Dulce)
                            nextTierTarget = 3;
                        }
                    }
                    else
                    {
                        if (dailyRealizedPnL < DailyGoal_Piso1)
                        {
                            nextMilestone = DailyGoal_Piso1; // $400 ES
                            nextTierTarget = 1;
                        }
                        else if (dailyRealizedPnL < DailyGoal_Piso2)
                        {
                            nextMilestone = DailyGoal_Piso2; // $600 ES
                            nextTierTarget = 2;
                        }
                        else if (dailyRealizedPnL < DailyGoal_Piso3)
                        {
                            nextMilestone = DailyGoal_Piso3; // $900 ES (Modo Dulce)
                            nextTierTarget = 3;
                        }
                    }

                    double dollarsPerPoint = currentQty * Instrument.MasterInstrument.PointValue;
                    if (nextMilestone > 0.0 && dollarsPerPoint > 0)
                    {
                        double rawDistanceToMilestone = nextMilestone - dailyRealizedPnL;
                        double minHealthyDistance = MinTrancaDistanceDollars;

                        // FILTRO ANTI-ASFIXIA:
                        // Si falta una mincha para la meta, apagamos la tranca para no estrangular el trade.
                        // El trade corre libre con la gestión natural del As.
                        if (rawDistanceToMilestone < minHealthyDistance && !trancaActive)
                        {
                            // Tranca inhibida por Anti-Asfixia: el trade respira libremente
                        }
                        else
                        {
                            // ANCLAJE DE TITANIO SOBRE EL ESCALÓN:
                            double effectiveAnchorMilestone = nextMilestone + TrancaAnchorDollars;
                            double distanceToAnchor = effectiveAnchorMilestone - dailyRealizedPnL;

                            double conquestRequiredDollars = distanceToAnchor + TrancaConquestBufferDollars;
                            double lockRequiredDollars = distanceToAnchor + TrancaSafetyDollars;
                            double floatingGainDollars = (Close[0] - entryPrice) * dollarsPerPoint;
                            double favorableGainDollars = (High[0] - entryPrice) * dollarsPerPoint;

                            // 1. ACTIVACIÓN DE LA TRANCA DE ADAMANTIUM: Requiere penetración con fuerza (Conquest Buffer de 4 ticks)
                            if (!trancaActive && (favorableGainDollars >= conquestRequiredDollars || floatingGainDollars >= conquestRequiredDollars))
                            {
                                trancaActive = true;
                                trancaArmedBar = CurrentBar;
                                trancaMilestoneLevel = effectiveAnchorMilestone;
                                double lockPoints = lockRequiredDollars / dollarsPerPoint;
                                trancaPrice = Instrument.MasterInstrument.RoundToTickSize(entryPrice + lockPoints);

                                double bonusPoints = TrancaBonusDollars / dollarsPerPoint;
                                trancaBonusPrice = Instrument.MasterInstrument.RoundToTickSize(trancaPrice + bonusPoints);

                                Print(string.Format("****************************************************************************************\n" +
                                                    "{0} - [CASCADA_VEGA v10.0 | ¡TRANCA DE ADAMANTIUM CLAVADA! ESCALÓN {1} CONQUISTADO]\n" +
                                                    "¡QUÉ GROSERÍA MI PEZ! El mercado perforó con fuerza la meta del Escalón {1} (${2:F2} USD).\n" +
                                                    "Tranca de Adamantium anclada en {3:F2} (Garantiza cerrar en ${4:F2} USD netos tras comisiones y slippage).\n" +
                                                    "Sprint Bonus armado en {5:F2} buscando +${6:F2} USD adicionales. ¡A romperla sin miedo!\n" +
                                                    "****************************************************************************************",
                                    Time[0], nextTierTarget, nextMilestone, trancaPrice, effectiveAnchorMilestone, trancaBonusPrice, TrancaBonusDollars));
                            }

                            // 2. GESTIÓN MIENTRAS LA TRANCA ESTÁ ACTIVA
                            if (trancaActive)
                            {
                                string exitSignal = currentAce == AceType.As4_Cascada50 ? "Cascada50_Long" :
                                                    (currentAce == AceType.As2_SOBB ? "SOBB_Long" :
                                                    (currentAce == AceType.As1_Zona1_100Bar ? "Z1-100Bar_Long" : "Ratchet_Long"));

                                // A) SPRINT BONUS ALCANZADO (+ $100 USD adicionales conquistados)
                                if (Close[0] >= trancaBonusPrice || High[0] >= trancaBonusPrice)
                                {
                                    if (currentAce == AceType.As3_Ratchet && activeTradeContracts >= 2 && !ratchetC1Exited)
                                    {
                                        ratchetC1Exited = true;
                                        ExitLong(1, "Exit_Ratchet_C1_Tranca", exitSignal);
                                        int remainingAfterC1 = Math.Max(0, currentQty - 1);
                                        activeTradeContracts = remainingAfterC1;
                                        double c1GainTicks = Math.Max(1.0, (Close[0] - entryPrice) / TickSize);
                                        double actualGain = (Close[0] - entryPrice) * (1 * Instrument.MasterInstrument.PointValue);
                                        Print(string.Format("****************************************************************************************\n" +
                                                            "{0} - [CASCADA_VEGA v{1} | CONTRATO 1 CAJERO COBRADO EN TRANCA]\n" +
                                                            "¡PUM, ADIÓS! Sprint Bonus alcanzado en {2:F2}. Ganancia de Contrato 1 (+${3:F2} USD) sellada en el banco.\n" +
                                                            "Contratos restantes ({4}) continúan surfeando con Pisos de Cemento estructurales.\n" +
                                                            "****************************************************************************************",
                                            Time[0], STRATEGY_VERSION, Close[0], actualGain, remainingAfterC1));
                                        if (ActivateRatchetGlobalBreakEven(MarketPosition.Long, entryPrice, c1GainTicks, remainingAfterC1, exitSignal))
                                            return;
                                    }
                                    else if (currentAce == AceType.As3_Ratchet && activeTradeContracts >= 2 && ratchetC1Exited)
                                    {
                                        // Contrato 1 ya cobró; los contratos restantes siguen hacia sus Pisos de Cemento
                                    }
                                    else
                                    {
                                        ExitLong("Exit_Tranca_TP_Bonus", exitSignal);
                                        double actualGain = (Close[0] - entryPrice) * dollarsPerPoint;
                                        Print(string.Format("****************************************************************************************\n" +
                                                            "{0} - [CASCADA_VEGA v10.0 | ¡PUM, ADIÓS! SPRINT BONUS CORONADO]\n" +
                                                            "¡GROSERÍA TOTAL! Alcanzó el TP Bonus en {1:F2}. Ganancia de +${2:F2} USD asegurada.\n" +
                                                            "Escalón {3} superado con creces. ¡Dinero blindado en la caja fuerte!\n" +
                                                            "****************************************************************************************",
                                            Time[0], Close[0], actualGain, nextTierTarget));
                                        return;
                                    }
                                }

                                // B) RETROCESO DETENIDO EN SECO POR LA TRANCA DE ADAMANTIUM
                                // CERO AUTODISPARO: En la misma barra donde se armó solo salimos si Close[0] cae bajo la tranca;
                                // en barras posteriores evaluamos si Low[0] toca o perfora la tranca.
                                bool retrocesoConfirmadoLong = (Close[0] <= trancaPrice) || (CurrentBar > trancaArmedBar && Low[0] <= trancaPrice);

                                if (retrocesoConfirmadoLong)
                                {
                                    if (currentAce == AceType.As3_Ratchet)
                                    {
                                        // En Ratchet v8.0: La Tranca Universal SOLO liquida el Contrato 1 si aún no ha salido
                                        if (!ratchetC1Exited && activeTradeContracts >= 1)
                                        {
                                            ratchetC1Exited = true;
                                            ExitLong(1, "Exit_Ratchet_C1_Tranca", exitSignal);
                                            int remainingAfterC1 = Math.Max(0, currentQty - 1);
                                            activeTradeContracts = remainingAfterC1;
                                            double c1GainTicks = Math.Max(1.0, (Close[0] - entryPrice) / TickSize);
                                            double actualGain = (Close[0] - entryPrice) * (1 * Instrument.MasterInstrument.PointValue);
                                            Print(string.Format("****************************************************************************************\n" +
                                                                "{0} - [CASCADA_VEGA v{1} | CONTRATO 1 CAJERO COBRADO EN TRANCA POR RETROCESO]\n" +
                                                                "Tranca de Adamantium tocó retroceso en {2:F2}. Contrato 1 liquidado con ganancia (+${3:F2} USD).\n" +
                                                                "Contratos restantes ({4}) continúan surfeando hacia Pisos de Cemento estructurales.\n" +
                                                                "****************************************************************************************",
                                                Time[0], STRATEGY_VERSION, Close[0], actualGain, remainingAfterC1));
                                            if (ActivateRatchetGlobalBreakEven(MarketPosition.Long, entryPrice, c1GainTicks, remainingAfterC1, exitSignal))
                                                return;
                                        }
                                        // Si ratchetC1Exited ya es true, los contratos restantes NUNCA son liquidados por la Tranca de Retroceso
                                    }
                                    else
                                    {
                                        ExitLong("Exit_Tranca_Acero", exitSignal);
                                        double actualGain = (Close[0] - entryPrice) * dollarsPerPoint;
                                        Print(string.Format("****************************************************************************************\n" +
                                                            "{0} - [CASCADA_VEGA v10.0 | TRANCA DE ADAMANTIUM INDESTRUCTIBLE EJECUTADA]\n" +
                                                            "El mercado intentó retroceder pero chocó contra las Garras de Wolverine en {1:F2}.\n" +
                                                            "Trade liquidado con +${2:F2} USD netos garantizados. ¡Escalón {3} (${4:F2} USD) sellado para siempre!\n" +
                                                            "****************************************************************************************",
                                            Time[0], Close[0], actualGain, nextTierTarget, trancaMilestoneLevel > 0 ? trancaMilestoneLevel : effectiveAnchorMilestone));
                                        return;
                                    }
                                }
                            }
                        }
                    }
                }

                // --- AS 2: SOBB (SURFER OUT BIG BANDA - MONOCONTRATO QUIRÚRGICO CON OXÍGENO) ---
                if (currentAce == AceType.As2_SOBB)
                {
                    // 1. TOMA DE GANANCIAS / ACTIVACIÓN DE BREAK-EVEN (+10 TICKS)
                    if (!sobbLevel1Achieved && (currentGainTicks >= SobbTp1Ticks || peakGainTicks >= SobbTp1Ticks))
                    {
                        sobbLevel1Achieved = true;
                        Print(string.Format("{0} - [PAS - SOBB | ESCALÓN 1 SUPERADO] Ganancia: +{1:F1} tks. Stop protegido en BREAKEVEN +1tk ({2:F2}). ¡Riesgo CERO!",
                            Time[0], Math.Max(currentGainTicks, peakGainTicks), entryPrice + (1 * TickSize)));
                    }

                    // 2. GESTIÓN TRAS ALCANZAR BREAK-EVEN (NIVEL 1 SUPERADO):
                    if (sobbLevel1Achieved)
                    {
                        double bePrice = entryPrice + (1 * TickSize);

                        // A) Target de Expansión (+20 ticks = $250 ES / $25 MES)
                        if (currentGainTicks >= SobbTp2Ticks || peakGainTicks >= SobbTp2Ticks)
                        {
                            ExitLong("SOBB_Tp2_Expansion", "SOBB_Long");
                            Print(string.Format("{0} - [PAS - SOBB | TARGET EXPANSIÓN ALCANZADO] +{1} ticks (+${2:F2} USD). Victoria asegurada.",
                                Time[0], SobbTp2Ticks, (SobbTp2Ticks * TickSize * Instrument.MasterInstrument.PointValue)));
                            return;
                        }

                        // B) Salida por Ciclo Terminado (Repliegue real adentro de Banda Upper 3.5 tras ganar >= 14 ticks - SIN SUSTO DE TEMA 9)
                        if (peakGainTicks >= 14 && Close[0] < keltnerBig.Upper[0])
                        {
                            ExitLong("Exit_SOBB_CicloTerminado", "SOBB_Long");
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - CICLO TERMINADO REAL] Repliegue adentro de Upper 3.5 ({1:F2}). Salida a Mercado @ ~{2:F2} (+{3:F1} tks pico).",
                                Time[0], keltnerBig.Upper[0], Close[0], peakGainTicks));
                            return;
                        }

                        // C) Stop de Protección en Break-Even + 1 tick
                        if (Close[0] <= bePrice || Low[0] <= bePrice)
                        {
                            ExitLong("SOBB_Stop_BE", "SOBB_Long");
                            Print(string.Format("{0} - [PAS - SOBB | SALIDA EN BREAKEVEN] Posición protegida cerrada en {1:F2} tras amague.",
                                Time[0], bePrice));
                            return;
                        }
                    }
                    // 3. STOP LOSS INICIAL ESTRUCTURAL CON OXÍGENO (ANTES DE TOCAR BREAK-EVEN):
                    else
                    {
                        // SL Estructural en Banda Pequeña Lower 1.75 con tope máximo de seguridad (SobbMaxSlTicks = 24 ticks = -$300 USD máx)
                        double structuralSl = keltnerSmall.Lower[0] - (2 * TickSize);
                        double maxSafeSl = entryPrice - (SobbMaxSlTicks * TickSize);
                        double slPrice = Math.Max(structuralSl, maxSafeSl);

                        if (Close[0] <= slPrice || Low[0] <= slPrice)
                        {
                            ExitLong("SOBB_SL_Estructural", "SOBB_Long");
                            Print(string.Format("{0} - [PAS - SOBB | SL ESTRUCTURAL EJECUTADO] Precio perforó SL ({1:F2}) | Salida a Mercado @ ~{2:F2} (Riesgo acotado a 1 contrato).",
                                Time[0], slPrice, Close[0]));
                            return;
                        }
                    }

                    // Salida por Fin de Ciclo (EMA 200 corta banda inferior 3.5 para SOBB)
                    if (ema200[0] <= keltnerBig.Lower[0])
                    {
                        ExitLong("Exit_SOBB_FinCiclo", "SOBB_Long");
                        Print(string.Format("{0} - [PAS - SOBB | FIN DE CICLO] EMA200 ({1:F2}) cortó Lower 3.5 ({2:F2}) | Cierre total a Mercado @ ~{3:F2}",
                            Time[0], ema200[0], keltnerBig.Lower[0], Close[0]));
                    }
                }
                // --- AS 3: RATCHET v9.0 (SWING SURFER 1/2/3 CONTRATOS - PISOS DE CEMENTO + BE GLOBAL) ---
                else if (currentAce == AceType.As3_Ratchet)
                {
                    if (SyncRatchetCajeroAndOrders(MarketPosition.Long, entryPrice, currentQty, "Ratchet_Long"))
                        return;

                    double midline = keltnerBig.Midline[0];
                    double upperSmall = keltnerSmall.Upper[0];
                    double upperBig = keltnerBig.Upper[0];

                    // 1. ASCENSO DE PISOS DE CEMENTO (ADAPTADO A LA ZONA DE NACIMIENTO)
                    if (ratchetStartingZone == 0)
                    {
                        // ZONA BAJA (<= Midline): Conquista progresiva estándar
                        if (ratchetPisoConquistado == 0 && Low[0] >= (midline + (1 * TickSize)))
                        {
                            ratchetPisoConquistado = 1;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | PISO 1 CONQUISTADO] Barra con despegue real sobre Línea Media ({1:F2} >= {2:F2} + 1tk). Piso de cemento armado en Línea Media.",
                                Time[0], Low[0], midline));
                        }
                        if (ratchetPisoConquistado == 1 && Low[0] >= (upperSmall + (1 * TickSize)))
                        {
                            ratchetPisoConquistado = 2;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | PISO 2 CONQUISTADO] Barra con despegue real sobre Upper 1.75 ({1:F2} >= {2:F2} + 1tk). Piso de cemento elevado a Banda Pequeña.",
                                Time[0], Low[0], upperSmall));
                        }
                        if (ratchetPisoConquistado == 2 && Low[0] >= (upperBig + (1 * TickSize)))
                        {
                            ratchetPisoConquistado = 3;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | PISO 3 CONQUISTADO] Barra con despegue real sobre Upper 3.5 ({1:F2} >= {2:F2} + 1tk). Fuga exterior en órbita.",
                                Time[0], Low[0], upperBig));
                        }
                    }
                    else if (ratchetStartingZone == 1)
                    {
                        // ZONA MEDIA (Midline a Upper 1.75): SL inicial fijo bajo el Swing.
                        // Solo sube a Piso 2 cuando conquiste la Banda Azul con despegue.
                        if (ratchetPisoConquistado < 2 && Low[0] >= (upperSmall + (1 * TickSize)))
                        {
                            ratchetPisoConquistado = 2;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | PISO 2 CONQUISTADO] Entrada Zona Media superó con despegue Upper 1.75 ({1:F2} >= {2:F2} + 1tk). Piso elevado a Banda Pequeña.",
                                Time[0], Low[0], upperSmall));
                        }
                        if (ratchetPisoConquistado == 2 && Low[0] >= (upperBig + (1 * TickSize)))
                        {
                            ratchetPisoConquistado = 3;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | PISO 3 CONQUISTADO] Barra con despegue real sobre Upper 3.5 ({1:F2} >= {2:F2} + 1tk). Fuga exterior en órbita.",
                                Time[0], Low[0], upperBig));
                        }
                    }
                    else if (ratchetStartingZone == 2)
                    {
                        // MODO COHETE (> Upper 1.75): Piso inicial de resguardo es la LÍNEA MEDIA.
                        // No activa Piso 2 para evitar que la banda azul por debajo del precio de compra actúe como trampa de salida.
                        // Solo sube a Piso 3 cuando una vela flote con despegue sobre Upper 3.5.
                        if (ratchetPisoConquistado < 3 && Low[0] >= (upperBig + (1 * TickSize)))
                        {
                            ratchetPisoConquistado = 3;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | PISO 3 CONQUISTADO] Cohete superó con despegue Upper 3.5 ({1:F2} >= {2:F2} + 1tk). Piso elevado a Banda Grande.",
                                Time[0], Low[0], upperBig));
                        }
                    }

                    // 1.1 LIQUIDACIÓN CONTRATO 2: EL FRANCOTIRADOR (Upper 3.5 + Offset ticks)
                    if (ratchetEntryQty >= 2 && !ratchetC2Exited)
                    {
                        double targetC2Price = upperBig + (RatchetC2UpperBigOffsetTicks * TickSize);
                        if (Close[0] >= targetC2Price || High[0] >= targetC2Price)
                        {
                            string c2FromSig = (ratchetEntryQty == 2 || (ratchetEntryQty >= 3 && RatchetModern3ContractsMode)) ? "Ratchet_Long_C2" : "Ratchet_Long";
                            if (currentQty >= 2)
                            {
                                ratchetC2Exited = true;
                                ExitLong(1, "Exit_Ratchet_C2_Upper35", c2FromSig);
                                activeTradeContracts = Math.Max(0, currentQty - 1);
                                Print(string.Format("{0} - [CASCADA_VEGA v{1} | CONTRATO 2 FRANCOTIRADOR LIQUIDADO] 1 contrato cobrado en el techo de Upper 3.5 (+{2}tk) @ ~{3:F2}. Queda el Contrato 3 (Astronauta) en órbita.",
                                    Time[0], STRATEGY_VERSION, RatchetC2UpperBigOffsetTicks, targetC2Price));
                            }
                            else if (currentQty == 1)
                            {
                                ratchetC2Exited = true;
                                ExitLong(1, "Exit_Ratchet_C2_Upper35", c2FromSig);
                                activeTradeContracts = 0;
                                Print(string.Format("{0} - [CASCADA_VEGA v{1} | CONTRATO 2 LIQUIDADO EN BANDA 3.5] Último contrato cobrado en el techo de Upper 3.5 (+{2}tk) @ ~{3:F2}. ¡Ganancia en el banco sin flotar!",
                                    Time[0], STRATEGY_VERSION, RatchetC2UpperBigOffsetTicks, targetC2Price));
                                return;
                            }
                        }
                    }

                    // FASE 4: MODO AHOGO CEÑIDO / CLÍMAX PARABÓLICO (Exclusivo Modo 3 Contratos: Astronauta)
                    double ticksAfueraUpperBig = (Close[0] - upperBig) / TickSize;
                    if (ratchetEntryQty >= 3 && !ratchetChokeActive && ticksAfueraUpperBig >= RatchetChokeOutsideTicks)
                    {
                        ratchetChokeActive = true;
                        Print(string.Format("{0} - [CASCADA_VEGA v10.1 | FASE 4 MODO AHOGO ACTIVADO] Superó {1:F1} ticks fuera de Upper 3.5 ({2:F2}). Trailing ceñido a {3} ticks del High activado.",
                            Time[0], ticksAfueraUpperBig, upperBig, RatchetChicleTicks));
                    }

                    // 2. EJECUCIÓN DE SALIDAS (LIQUIDA TODOS LOS CONTRATOS RESTANTES SI SE PIERDE EL PISO)
                    int barsInTradeLong = (ratchetEntryBar > 0) ? (CurrentBar - ratchetEntryBar) : 0;

                    // FASE 0.1: FRENO DE EMERGENCIA: ABORTO EN CUNA (ANTI-MUERTE SÚBITA v8.3)
                    // Si el trade apenas nació (2 a N barras) y el mercado se voltea con 2 velas rojas consecutivas bajo entrada y TEMA9 doblada:
                    // Abortamos de inmediato para cortar la pérdida a una fracción minúscula vs el SL inicial completo.
                    if (RatchetAbortoCunaEnabled && barsInTradeLong >= 2 && barsInTradeLong <= RatchetCunaMaxBars && !ratchetC1Exited && ratchetPisoConquistado == 0)
                    {
                        bool enPerdida = Close[0] < entryPrice;
                        bool dosVelasEnContra = (Close[0] < Open[0]) && (Close[1] < Open[1]);
                        bool temaDobladaEnContra = tema9[0] < tema9[1];

                        if (enPerdida && dosVelasEnContra && temaDobladaEnContra)
                        {
                            ratchetLongCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                            ratchetShortCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;

                            PrintAndBuffer(string.Format("*************************************************************************************************************\n" +
                                                "{0} - [CASCADA_VEGA v{7} | FRENO DE CUNA EJECUTADO (LARGO)] Barra {1} en posición. 2 velas rojas consecutivas bajo entrada ({2:F2} < {3:F2}) con TEMA9 doblada.\n" +
                                                ">>> Trade abortado a tiempo para recortar pérdida a solo {4:F2} pts ({5:F1} ticks) vs tope máx {6}tk.\n" +
                                                "*************************************************************************************************************",
                                Time[0], barsInTradeLong, Close[0], entryPrice, (entryPrice - Close[0]), (entryPrice - Close[0]) / TickSize, RatchetMaxSlTicks, STRATEGY_VERSION));
                            ExitLong(currentQty, "Exit_Ratchet_AbortoCuna", "");
                            return;
                        }
                    }

                    // FASE 0.3: ABORTO TEMPRANO POR SWING HIGH PREMATURO (v7.0 - ACCIÓN DEL PRECIO PURA)
                    if (RatchetEarlySwingAbortEnabled && barsInTradeLong >= RatchetEarlySwingMaxBars && !ratchetEarlySwingPassed && !ratchetC1Exited)
                    {
                        int strength = Math.Max(1, RatchetSwingStrength);
                        int swingHighBarAgo = swing4.SwingHighBar(0, 1, 60);
                        if (swingHighBarAgo >= 0)
                        {
                            double swingHighPrice = High[swingHighBarAgo];
                            
                            bool isRelevantCeiling = (swingHighBarAgo - strength <= barsInTradeLong) || 
                                                    (swingHighPrice >= entryPrice && swingHighPrice <= entryPrice + (16 * TickSize));
                            
                            if (isRelevantCeiling)
                            {
                                double thresholdPrice = swingHighPrice + (RatchetEarlySwingConfirmTicks * TickSize);
                                if (Close[0] <= thresholdPrice)
                                {
                                    ratchetLongCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                                    ratchetShortCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                                    PrintAndBuffer(string.Format("{0} - [CASCADA_VEGA v{8} | ABORTO TEMPRANO SWING PREMATURO LONG] Barra {1} tras entrada. Techo Swing High en {2:F2} ({3}b atrás). Precio actual ({4:F2} <= {5:F2}) no logró superarlo. Aborto ejecutado. Cuarentena de {6} barras activa hasta barra {7}.",
                                        Time[0], barsInTradeLong, swingHighPrice, swingHighBarAgo, Close[0], thresholdPrice, RatchetLossCooldownBars, ratchetLongCooldownUntilBar, STRATEGY_VERSION));
                                    ExitLong(currentQty, "Exit_Ratchet_SwingPrematuro", "");
                                    return;
                                }
                                else
                                {
                                    ratchetEarlySwingPassed = true;
                                    Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SWING TEMPRANO SUPERADO LONG] Barra {1}. Precio ({2:F2} > {3:F2}) rompió el techo. Prueba superada, trade continúa libre.",
                                        Time[0], barsInTradeLong, Close[0], thresholdPrice));
                                }
                            }
                            else
                            {
                                ratchetEarlySwingPassed = true;
                            }
                        }
                    }

                    // FASE 0.5: CHEQUEO DE SALUD DEL TRADE (HEALTH-CHECK TRAS N BARRAS - v7.0)
                    if (RatchetHealthCheckEnabled && barsInTradeLong >= RatchetHealthCheckBars && !ratchetC1Exited)
                    {
                        double currentPnlTicks = (Close[0] - entryPrice) / TickSize;
                        double normSlopeHealth = GetNormalizedSlope(keltnerBig.Midline);
                        if (currentPnlTicks <= RatchetHealthCheckMaxPnlTicks && normSlopeHealth <= 0)
                        {
                            ExitLong(currentQty, "Exit_Ratchet_Asfixia", "");
                            ratchetLongCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                            ratchetShortCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SALIDA ASFIXIA LONG] Trade estancado ({1:F1} ticks PnL <= {2}tk tras {3} barras) y Pendiente Línea Media en contra ({4:F4} <= 0). Aborto de seguridad ejecutado. Cuarentena de {5} barras activa hasta barra {6}.",
                                Time[0], currentPnlTicks, RatchetHealthCheckMaxPnlTicks, barsInTradeLong, normSlopeHealth, RatchetLossCooldownBars, ratchetLongCooldownUntilBar));
                            return;
                        }
                    }

                    // A) Si Fase 4 Choke está activo: Salida ceñida a 4 ticks del High
                    if (ratchetChokeActive)
                    {
                        double chokeSl = highestPriceSinceEntry - (RatchetChicleTicks * TickSize);
                        if (Close[0] <= chokeSl || Low[0] <= chokeSl)
                        {
                            ExitLong(currentQty, "Exit_Ratchet_Choke4tk", "");
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SALIDA CHOKE PARABÓLICO] Liquidado en la cima @ ~{1:F2} (Pico: {2:F2} | Trailing {3}tk). ¡Grosería de trade!",
                                Time[0], Close[0], highestPriceSinceEntry, RatchetChicleTicks));
                            return;
                        }
                    }
                    // B) Si Piso 3 está conquistado (Banda Grande Upper 3.5): Salida si una barra completa flota abajo de Upper 3.5
                    else if (ratchetPisoConquistado == 3)
                    {
                        if (High[0] < upperBig)
                        {
                            ExitLong(currentQty, "Exit_Ratchet_PisoUpper35", "");
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SALIDA PISO 3 UPPER 3.5] Barra completica perforó Upper 3.5 hacia abajo ({1:F2} < {2:F2}). Ganancia estelar embolsillada.",
                                Time[0], High[0], upperBig));
                            return;
                        }
                    }
                    // C) Si Piso 2 está conquistado (Banda Pequeña Upper 1.75 - Gestión Dinámica v7.0):
                    else if (ratchetPisoConquistado == 2)
                    {
                        double normSlope = GetNormalizedSlope(keltnerBig.Midline);
                        // Si la Línea Media tiene pendiente a favor (> 0): Piso de resguardo en Línea Media (oxígeno para el rally)
                        if (normSlope > 0)
                        {
                            if (High[0] < midline)
                            {
                                ExitLong(currentQty, "Exit_Ratchet_PisoMidline", "");
                                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SALIDA PISO 2 LÍNEA MEDIA] Pendiente alcista ({1:F4} > 0). Barra perforó Línea Media ({2:F2} < {3:F2}). Resguardo en Línea Media.",
                                    Time[0], normSlope, High[0], midline));
                                return;
                            }
                        }
                        else
                        {
                            // Si la Línea Media es plana o contraria (<= 0): Piso ceñido detrasito de Upper 1.75 (asegura tramo superior)
                            if (High[0] < upperSmall)
                            {
                                ExitLong(currentQty, "Exit_Ratchet_PisoUpper175", "");
                                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SALIDA PISO 2 UPPER 1.75] Pendiente plana o contraria ({1:F4} <= 0). Barra perforó Upper 1.75 ({2:F2} < {3:F2}). Tramo superior asegurado.",
                                    Time[0], normSlope, High[0], upperSmall));
                                return;
                            }
                        }
                    }
                    // D) Si Piso 1 está conquistado (Línea Media), O si Nació en Modo Cohete (ratchetStartingZone == 2):
                    // Salida si una barra completa cruza todita hacia abajo de la Línea Media (High[0] < midline)
                    else if (ratchetPisoConquistado == 1 || ratchetStartingZone == 2)
                    {
                        if (High[0] < midline)
                        {
                            ExitLong(currentQty, "Exit_Ratchet_PisoMidline", "");
                            if (Close[0] <= entryPrice)
                            {
                                ratchetLongCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                                ratchetShortCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                            }
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SALIDA PISO LÍNEA MEDIA] Barra completa perforó Línea Media hacia abajo ({1:F2} < {2:F2}). Contratos restantes protegidos en Línea Media.",
                                Time[0], High[0], midline));
                            return;
                        }
                    }
                    // E) Piso 0: Stop Loss inicial o Break-Even Global con Colchón tras cobrar C1 (v9.0)
                    else
                    {
                        double effectiveInitialSl = (ratchetCurrentStopPrice > 0) ? ratchetCurrentStopPrice : Math.Max(ratchetInitialSlPrice, entryPrice - (RatchetMaxSlTicks * TickSize));
                        if (Close[0] <= effectiveInitialSl || Low[0] <= effectiveInitialSl)
                        {
                            ExitLong(currentQty, "Exit_Ratchet_SlInicial", "");
                            if (!ratchetGlobalBeActivated)
                            {
                                ratchetLongCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                                ratchetShortCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                            }
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | {2} EJECUTADO] Precio perforó SL ({3:F2}). Salida de seguridad controlada.",
                                Time[0], STRATEGY_VERSION, ratchetGlobalBeActivated ? "BE GLOBAL" : "SL INICIAL", effectiveInitialSl));
                            return;
                        }
                    }
                }
                // --- GESTIÓN AS 1: ZONA 1 (ESCALONAMIENTO 3 FASES CON RUNNER AHOGO + MIDLINE SL) ---
                else if (currentAce == AceType.As1_Zona1_100Bar)
                {
                    double maxProfitTicks = (highestPriceSinceEntry - entryPrice) / TickSize;

                    // Si estamos operando con 1 solo contrato (por desescalado tras pérdida o regla de piso):
                    if (activeTradeContracts == 1)
                    {
                        // Target pasivo de +8 ticks
                        if (maxProfitTicks >= Zone1Tp1Ticks || currentGainTicks >= Zone1Tp1Ticks)
                        {
                            ExitLong("Z1_Mono_Tp", "Z1-100Bar_Long");
                            Print(string.Format("{0} - [PAS - Z1-100B | MONOCONTRATO TP COBRADO] +{1} ticks (+${2:F2}). ¡Ganancia asegurada!",
                                Time[0], Zone1Tp1Ticks, Zone1Tp1Ticks * TickSize * Instrument.MasterInstrument.PointValue));
                            return;
                        }

                        // Stop Loss en Línea Media con TOPE MÁXIMO de seguridad de 14 ticks:
                        double naturalSl = keltnerBig.Midline[0] - (SlOffsetTicks * TickSize);
                        double slPrice = Math.Max(naturalSl, entryPrice - (14 * TickSize));

                        if (Close[0] <= slPrice || Low[0] <= slPrice)
                        {
                            ExitLong("Z1_Mono_SL", "Z1-100Bar_Long");
                            Print(string.Format("{0} - [PAS - Z1-100B | MONOCONTRATO SL EJECUTADO] Precio perforó SL ({1:F2}) | Salida a Mercado @ ~{2:F2}",
                                Time[0], slPrice, Close[0]));
                            return;
                        }
                    }
                    else
                    {
                        // MULTICONTRATO (2 o 3 contratos)
                        // CONTRATO 1: Target Límite pasivo a +8 ticks (Zone1Tp1Ticks) ejecutado o detectado
                        if (!z1C1Achieved && (currentQty < activeTradeContracts || maxProfitTicks >= Zone1Tp1Ticks || currentGainTicks >= Zone1Tp1Ticks))
                        {
                            z1C1Achieved = true;
                            if (currentQty >= 3)
                            {
                                ExitLong(1, "Z1_C1_Tp8", "Z1-100Bar_Long");
                            }
                            Print(string.Format("{0} - [PAS - Z1-100B | FASE 1 SUPERADA] C1 ejecutado a +{1} ticks (+${2:F2}). Stop blindado en BREAKEVEN +1tk ({3:F2}). ¡Riesgo CERO!",
                                Time[0], Zone1Tp1Ticks, Zone1Tp1Ticks * TickSize * Instrument.MasterInstrument.PointValue, entryPrice + (1 * TickSize)));
                        }

                        // CONTRATO 2: Target Límite pasivo a +16 ticks (Zone1Tp2Ticks) ejecutado o detectado
                        if (z1C1Achieved && !z1C2Achieved && (currentQty <= 1 || maxProfitTicks >= Zone1Tp2Ticks || currentGainTicks >= Zone1Tp2Ticks))
                        {
                            z1C2Achieved = true;
                            z1ChokeActive = true;
                            if (currentQty >= 2)
                            {
                                ExitLong(1, "Z1_C2_Tp16", "Z1-100Bar_Long");
                            }
                            Print(string.Format("{0} - [PAS - Z1-100B | FASE 2 SUPERADA] C2 cobrado a +{1} ticks (+${2:F2}). Contrato 3 Runner en MODO AHOGO a {3} ticks del High.",
                                Time[0], Zone1Tp2Ticks, Zone1Tp2Ticks * TickSize * Instrument.MasterInstrument.PointValue, Zone1ChokeTicks));
                        }

                        // CONTRATO 3 (RUNNER): Modo Ahogo a 8 ticks del pico (Zone1ChokeTicks)
                        if (z1ChokeActive || (z1C1Achieved && z1C2Achieved))
                        {
                            double chokeSl = highestPriceSinceEntry - (Zone1ChokeTicks * TickSize);
                            if (Close[0] <= chokeSl || Low[0] <= chokeSl)
                            {
                                ExitLong("Z1_C3_RunnerAhogo", "Z1-100Bar_Long");
                                Print(string.Format("{0} - [PAS - Z1-100B | RUNNER AHOGADO EN LA CIMA] Salida a Mercado @ ~{1:F2} (Pico: {2:F2}). ¡Ganancia máxima asegurada!",
                                    Time[0], Close[0], highestPriceSinceEntry));
                            }
                        }
                        // Stop de Resguardo tras cobrar C1: BreakEven + 1 tick
                        else if (z1C1Achieved)
                        {
                            double bePrice = entryPrice + (1 * TickSize);
                            if (Close[0] <= bePrice || Low[0] <= bePrice)
                            {
                                ExitLong("Z1_Stop_BE", "Z1-100Bar_Long");
                                Print(string.Format("{0} - [PAS - Z1-100B | SALIDA EN BREAKEVEN] Posición restante protegida en {1:F2}. Salida sin pérdida.",
                                    Time[0], bePrice));
                            }
                        }
                        // Stop Inicial antes de C1 (Línea Media con TOPE DE 14 TICKS):
                        else
                        {
                            double naturalSl = keltnerBig.Midline[0] - (SlOffsetTicks * TickSize);
                            double slPrice = Math.Max(naturalSl, entryPrice - (14 * TickSize));

                            if (Close[0] <= slPrice || Low[0] <= slPrice)
                            {
                                ExitLong("SL_Midline_Zona1", "Z1-100Bar_Long");
                                Print(string.Format("{0} - [PAS - Z1-100B | SL MIDLINE] Precio tocó Midline ({1:F2}) | Salida a Mercado @ ~{2:F2}",
                                    Time[0], slPrice, Close[0]));
                            }
                        }
                    }
                }
                // --- GESTIÓN AS 5: EXTREMO A EXTREMO (1 CONTRATO) LONG ---
                else if (currentAce == AceType.As5_ExtremoExtremo)
                {
                    string sig = "Extremo_Long";
                    double midline = keltnerBig.Midline[0];
                    double upperSmall = keltnerSmall.Upper[0];
                    double upperBig = keltnerBig.Upper[0];

                    // A) Stop Loss activo (broker + cierre Close[0])
                    if (extremoCurrentStopPrice > 0)
                    {
                        bool touchedLater = (extremoBeActivated && CurrentBar > extremoBeArmedBar && Low[0] <= extremoCurrentStopPrice);
                        if (Close[0] <= extremoCurrentStopPrice || touchedLater)
                        {
                            string exitLabel = extremoBeActivated ? "Exit_Extremo_BE" : "Exit_Extremo_SL";
                            if (!extremoBeActivated)
                                extremoCooldownUntilBar = CurrentBar + ExtremoCooldownBars;
                            ExitLong(1, exitLabel, sig);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | {2} LONG] Salida en {3:F2}.",
                                Time[0], STRATEGY_VERSION, exitLabel, extremoCurrentStopPrice));
                            return;
                        }
                    }

                    // B) Break-Even protector (+2tk) al tocar Línea Blanca (Midline)
                    if (ExtremoMoveBeAtMidline && !extremoBeActivated && CurrentBar > entryBarGlobal && (High[0] >= midline || Close[0] >= midline))
                    {
                        double bePrice = Instrument.MasterInstrument.RoundToTickSize(entryPrice + (2 * TickSize));
                        if (bePrice > extremoCurrentStopPrice)
                        {
                            extremoBeActivated = true;
                            extremoBeArmedBar = CurrentBar;
                            extremoCurrentStopPrice = bePrice;
                            SetStopLoss(sig, CalculationMode.Price, extremoCurrentStopPrice, false);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | AS 5 BE+2tk EN MIDLINE LONG] SL movido a {2:F2}.",
                                Time[0], STRATEGY_VERSION, extremoCurrentStopPrice));
                        }
                    }

                    // C) Take Profit o Choke 4tk en banda opuesta
                    if (ExtremoTargetMode == ExtremoTargetModeEnum.Banda35_Choke4tk)
                    {
                        double triggerBand = upperBig + (ExtremoTargetOffsetTicks * TickSize);
                        if (!extremoChokeActive && (Close[0] - upperBig) / TickSize >= RatchetChokeOutsideTicks)
                        {
                            extremoChokeActive = true;
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | AS 5 CHOKE 4tk ACTIVADO LONG] Superó Upper 3.5.",
                                Time[0], STRATEGY_VERSION));
                        }
                        if (extremoChokeActive)
                        {
                            double chokeSl = highestPriceSinceEntry - (RatchetChicleTicks * TickSize);
                            if (Close[0] <= chokeSl || Low[0] <= chokeSl)
                            {
                                ExitLong(1, "Exit_Extremo_Choke4tk", sig);
                                return;
                            }
                        }
                        else if (Close[0] >= triggerBand)
                        {
                            double lockFloor = Instrument.MasterInstrument.RoundToTickSize(triggerBand - (RatchetChicleTicks * TickSize));
                            if (lockFloor > extremoCurrentStopPrice)
                            {
                                extremoBeActivated = true;
                                extremoBeArmedBar = CurrentBar;
                                extremoCurrentStopPrice = lockFloor;
                                SetStopLoss(sig, CalculationMode.Price, extremoCurrentStopPrice, false);
                            }
                        }
                    }
                    else
                    {
                        double rawTarget = (ExtremoTargetMode == ExtremoTargetModeEnum.Banda175Opuesta)
                            ? upperSmall
                            : (upperBig + (ExtremoTargetOffsetTicks * TickSize));
                        double dynTarget = Instrument.MasterInstrument.RoundToTickSize(rawTarget);
                        string exitSig = (ExtremoTargetMode == ExtremoTargetModeEnum.Banda175Opuesta) ? "Exit_Extremo_Band175" : "Exit_Extremo_Band35";
                        if (Close[0] >= dynTarget)
                        {
                            ExitLong(1, exitSig, sig);
                            return;
                        }
                        ExitLongLimit(1, dynTarget, exitSig, sig);
                    }
                }
                // --- GESTIÓN AS 4: CASCADA SURFER MONOCONTRATO v14.4 (FRANCO-TIRADOR T1 / CLÍMAX RATCHET T2+ / TRAILING BANDA 1.75 CLOSE[0]) ---
                else if (currentAce == AceType.As4_Cascada50)
                {
                    // Evitamos salida prematura en la vela exacta de ejecución
                    if (CurrentBar <= entryBarGlobal) return;

                    double upperBigBand   = keltnerBig.Upper[0];
                    double upperSmallBand = keltnerSmall.Upper[0];
                    double midline        = keltnerBig.Midline[0];

                    // =========================================================================
                    // INJERTO FRANCO-TIRADOR TRADE 1 (v14.4) vs CLÍMAX RATCHET TRADES POSTERIORES
                    // =========================================================================
                    bool isFirstTradeOfDay = (GetTodayClosedTradesCount() == 0);

                    // --- CASO A: TRADE 1 CON TAKE PROFIT FIJO DE FRANCO-TIRADOR ---
                    if (UseT1FixedTp && isFirstTradeOfDay)
                    {
                        double effectiveT1FixedTpDollars = T1FixedTpDollars;
                        double t1TpTicks = Math.Round(effectiveT1FixedTpDollars / (activeTradeContracts * Instrument.MasterInstrument.PointValue * TickSize));
                        double t1TargetPrice = Instrument.MasterInstrument.RoundToTickSize(entryPrice + (t1TpTicks * TickSize));

                        // Orden Limit pasiva en el libro: exige llenado al precio exacto del blanco institucional o mejor
                        ExitLongLimit(activeTradeContracts, t1TargetPrice, "Exit_T1_TP_FrancoTirador", "Cascada50_Long");
                    }
                    // --- CASO B: TRADES 2 EN ADELANTE (CLÍMAX RATCHET ASFIXIANTE) ---
                    else if (UseClimaxRatchet)
                    {
                        double currentGainTicksLong = (High[0] - entryPrice) / TickSize;
                        double currentGainDollarsLong = currentGainTicksLong * (activeTradeContracts * Instrument.MasterInstrument.PointValue * TickSize);
                        double effectiveClimaxTriggerDollars = ClimaxTriggerDollars;

                        if (!isClimaxRatchetActive)
                        {
                            // Clímax se activa ÚNICA Y EXCLUSIVAMENTE al alcanzar la meta de dinero ($400 ES / $40 MES)
                            if (currentGainDollarsLong >= effectiveClimaxTriggerDollars)
                            {
                                isClimaxRatchetActive = true;
                                climaxPeakPrice = High[0];
                                Print(string.Format("{0} - [PAS v14.4 | CLÍMAX ACTIVADO EN LARGO] Ganancia Flotante alcanzó {1:C2} (Meta {2:C2}). Ratchet con respiro de {3} ticks activado.",
                                    Time[0], currentGainDollarsLong, effectiveClimaxTriggerDollars, ClimaxRatchetOffsetTicks));
                            }
                        }

                        if (isClimaxRatchetActive)
                        {
                            climaxPeakPrice = Math.Max(climaxPeakPrice, High[0]);
                            double climaxSlPrice = Instrument.MasterInstrument.RoundToTickSize(climaxPeakPrice - (ClimaxRatchetOffsetTicks * TickSize));

                            if (Close[0] <= climaxSlPrice || Low[0] <= climaxSlPrice)
                            {
                                ExitLong("Exit_Cascada_ClimaxRatchet", "Cascada50_Long");
                                double closedProfit = (Close[0] - entryPrice) * Instrument.MasterInstrument.PointValue;
                                Print(string.Format("{0} - [PAS v14.4 | LARGO COBRADO POR CLÍMAX RATCHET] Salida @ ~{1:F2} (Piso Ratchet @ {2:F2}, Pico @ {3:F2}, Respiro {4}tk) | PnL: {5:C2}",
                                    Time[0], Close[0], climaxSlPrice, climaxPeakPrice, ClimaxRatchetOffsetTicks, closedProfit));
                                return;
                            }
                        }
                    }

                    // Solo se activa si la vela está COMPLETAMENTE AFUERA de la Banda Grande 3.5 (suelo de vela por encima del techo 3.5)
                    if (Low[0] > upperBigBand)
                    {
                        cascadaReachedOutsideBigBand = true;
                    }

                    // FASE 1: Trailing en Banda Pequeña 1.75 (Línea Azul) SOLO si ya rompió la Banda Grande 3.5
                    if (cascadaReachedOutsideBigBand)
                    {
                        // En Largo: la banda trailing es upperSmallBand con respiro hacia abajo (CascadaBandOffsetTicks)
                        double bandSl = Instrument.MasterInstrument.RoundToTickSize(upperSmallBand - (CascadaBandOffsetTicks * TickSize));
                        bool shouldExit = CascadaExitOnCloseOnly ? (Close[0] <= bandSl) : (Close[0] <= bandSl || Low[0] <= bandSl);

                        if (shouldExit)
                        {
                            ExitLong("Exit_Cascada_Banda175", "Cascada50_Long");
                            double closedProfit = (Close[0] - entryPrice) * Instrument.MasterInstrument.PointValue;
                            Print(string.Format("{0} - [PAS v14.2 | LARGO CERRADO EN BANDA 1.75 (LÍNEA AZUL)] Vela {1} Banda 1.75 ({2:F2} con respiro {3}tk, SL @ {4:F2}) tras romper Banda Grande 3.5 | Salida @ ~{5:F2} (PnL estimado: {6:C2}).",
                                Time[0], (CascadaExitOnCloseOnly ? string.Format("CERRÓ @ {0:F2} <=", Close[0]) : "tocó/perforó"), upperSmallBand, CascadaBandOffsetTicks, bandSl, Close[0], closedProfit));
                            return;
                        }
                    }
                    // FASE 2: Stop Loss en Línea Media si aún no ha salido de la Banda Grande 3.5
                    else
                    {
                        double midlineSl = Instrument.MasterInstrument.RoundToTickSize(midline - (2 * TickSize));
                        double maxSafeSl = entryPrice - (CascadaMaxSlTicks * TickSize);
                        double dynamicSl = Math.Max(midlineSl, maxSafeSl);

                        if (Close[0] <= dynamicSl || Low[0] <= dynamicSl)
                        {
                            ExitLong("SL_Midline_Cascada", "Cascada50_Long");
                            double closedLoss = (Close[0] - entryPrice) * Instrument.MasterInstrument.PointValue;
                            Print(string.Format("{0} - [PAS v14.2 | LARGO CERRADO POR SL LÍNEA MEDIA] Precio perforó Midline ({1:F2}) | Salida a Mercado @ ~{2:F2} | PnL: {3:C2}",
                                Time[0], dynamicSl, Close[0], closedLoss));
                            return;
                        }
                    }
                }
            }
            // =========================================================================
            // SALIDAS EN POSICIÓN CORTA (ESPEJO INVERSO)
            // =========================================================================
            else if (Position.MarketPosition == MarketPosition.Short)
            {
                double currentGainTicks = (entryPrice - Low[0]) / TickSize;
                double currentGainDollars = currentGainTicks * (activeTradeContracts * Instrument.MasterInstrument.PointValue * TickSize);
                double peakGainTicks = (entryPrice - lowestPriceSinceEntry) / TickSize;
                double peakGainDollars = peakGainTicks * (activeTradeContracts * Instrument.MasterInstrument.PointValue * TickSize);

                // =========================================================================
                // TRANCA DE ADAMANTIUM (GARRAS DE WOLVERINE & FILTRO ANTI-ASFIXIA) v11.0 (CORTO)
                // 1. FILTRO ANTI-ASFIXIA: Si faltan menos de MinTrancaDistanceDollars ($125 ES / $12.5 MES)
                //    para la meta, la Tranca se APAGA para no asfixiar el trade por centavos.
                //    El trade corre libre con su gestión de As (Candado Cascada, TP2 SOBB, Zona 1, etc.).
                // 2. COLCHÓN DE CONQUISTA ADAMANTIUM: Para armarse, el mercado debe penetrar con fuerza
                //    superando el escalón por TrancaConquestBufferDollars ($35 ES / $3.5 MES).
                // 3. PISO BLINDADO GARANTIZADO: La Tranca se clava con TrancaCommissionBufferDollars ($15 ES / $1.5 MES),
                //    garantizando que al liquidar, la cuenta quede matemáticamente ADENTRO del nuevo escalón (>= $600 o $900).
                // 4. CERO AUTODISPARO: No evalúa el High[0] de la vela donde se armó; solo evalúa retrocesos
                //    en velas posteriores o si el precio de cierre Close[0] perfora la tranca hacia arriba.
                // =========================================================================
                if (UseDailyManagement && UseTrancaUniversal && currentAce != AceType.As5_ExtremoExtremo && !(currentAce == AceType.As3_Ratchet && (ratchetEntryQty <= 2 || RatchetModern3ContractsMode)))
                {
                    double nextMilestone = 0.0;
                    int nextTierTarget = 0;

                    if (TrancaOnlyFromTier2)
                    {
                        // Pista libre en piso inicial: solo trancamos al tocar Escalón 2 ($600) o Modo Dulce ($900)
                        if (dailyRealizedPnL < DailyGoal_Piso2)
                        {
                            nextMilestone = DailyGoal_Piso2; // $600 ES (Escalón 2)
                            nextTierTarget = 2;
                        }
                        else if (dailyRealizedPnL < DailyGoal_Piso3)
                        {
                            nextMilestone = DailyGoal_Piso3; // $900 ES (Modo Dulce)
                            nextTierTarget = 3;
                        }
                    }
                    else
                    {
                        if (dailyRealizedPnL < DailyGoal_Piso1)
                        {
                            nextMilestone = DailyGoal_Piso1; // $400 ES
                            nextTierTarget = 1;
                        }
                        else if (dailyRealizedPnL < DailyGoal_Piso2)
                        {
                            nextMilestone = DailyGoal_Piso2; // $600 ES
                            nextTierTarget = 2;
                        }
                        else if (dailyRealizedPnL < DailyGoal_Piso3)
                        {
                            nextMilestone = DailyGoal_Piso3; // $900 ES (Modo Dulce)
                            nextTierTarget = 3;
                        }
                    }

                    double dollarsPerPoint = currentQty * Instrument.MasterInstrument.PointValue;
                    if (nextMilestone > 0.0 && dollarsPerPoint > 0)
                    {
                        double rawDistanceToMilestone = nextMilestone - dailyRealizedPnL;
                        double minHealthyDistance = MinTrancaDistanceDollars;

                        // FILTRO ANTI-ASFIXIA:
                        // Si falta una mincha para la meta, apagamos la tranca para no estrangular el trade.
                        // El trade corre libre con la gestión natural del As.
                        if (rawDistanceToMilestone < minHealthyDistance && !trancaActive)
                        {
                            // Tranca inhibida por Anti-Asfixia: el trade respira libremente
                        }
                        else
                        {
                            // ANCLAJE DE TITANIO SOBRE EL ESCALÓN:
                            double effectiveAnchorMilestone = nextMilestone + TrancaAnchorDollars;
                            double distanceToAnchor = effectiveAnchorMilestone - dailyRealizedPnL;

                            double conquestRequiredDollars = distanceToAnchor + TrancaConquestBufferDollars;
                            double lockRequiredDollars = distanceToAnchor + TrancaSafetyDollars;
                            double floatingGainDollars = (entryPrice - Close[0]) * dollarsPerPoint;
                            double favorableGainDollars = (entryPrice - Low[0]) * dollarsPerPoint;

                            // 1. ACTIVACIÓN DE LA TRANCA DE ADAMANTIUM: Requiere penetración con fuerza (Conquest Buffer de 4 ticks)
                            if (!trancaActive && (favorableGainDollars >= conquestRequiredDollars || floatingGainDollars >= conquestRequiredDollars))
                            {
                                trancaActive = true;
                                trancaArmedBar = CurrentBar;
                                trancaMilestoneLevel = effectiveAnchorMilestone;
                                double lockPoints = lockRequiredDollars / dollarsPerPoint;
                                trancaPrice = Instrument.MasterInstrument.RoundToTickSize(entryPrice - lockPoints);

                                double bonusPoints = TrancaBonusDollars / dollarsPerPoint;
                                trancaBonusPrice = Instrument.MasterInstrument.RoundToTickSize(trancaPrice - bonusPoints);

                                Print(string.Format("****************************************************************************************\n" +
                                                    "{0} - [CASCADA_VEGA v10.0 | ¡TRANCA DE ADAMANTIUM CLAVADA! ESCALÓN {1} CONQUISTADO]\n" +
                                                    "¡QUÉ GROSERÍA MI PEZ! El mercado perforó con fuerza la meta del Escalón {1} (${2:F2} USD).\n" +
                                                    "Tranca de Adamantium anclada en {3:F2} (Garantiza cerrar en ${4:F2} USD netos tras comisiones y slippage).\n" +
                                                    "Sprint Bonus armado en {5:F2} buscando +${6:F2} USD adicionales. ¡A romperla sin miedo!\n" +
                                                    "****************************************************************************************",
                                    Time[0], nextTierTarget, nextMilestone, trancaPrice, effectiveAnchorMilestone, trancaBonusPrice, TrancaBonusDollars));
                            }

                            // 2. GESTIÓN MIENTRAS LA TRANCA ESTÁ ACTIVA
                            if (trancaActive)
                            {
                                string exitSignal = currentAce == AceType.As4_Cascada50 ? "Cascada50_Short" :
                                                    (currentAce == AceType.As2_SOBB ? "SOBB_Short" :
                                                    (currentAce == AceType.As1_Zona1_100Bar ? "Z1-100Bar_Short" : "Ratchet_Short"));

                                // A) SPRINT BONUS ALCANZADO (+ $100 USD adicionales conquistados)
                                if (Close[0] <= trancaBonusPrice || Low[0] <= trancaBonusPrice)
                                {
                                    if (currentAce == AceType.As3_Ratchet && activeTradeContracts >= 2 && !ratchetC1Exited)
                                    {
                                        ratchetC1Exited = true;
                                        ExitShort(1, "Exit_Ratchet_C1_Tranca", "Ratchet_Short");
                                        int remainingAfterC1 = Math.Max(0, currentQty - 1);
                                        activeTradeContracts = remainingAfterC1;
                                        double c1GainTicks = Math.Max(1.0, (entryPrice - Close[0]) / TickSize);
                                        double actualGain = (entryPrice - Close[0]) * (1 * Instrument.MasterInstrument.PointValue);
                                        Print(string.Format("****************************************************************************************\n" +
                                                            "{0} - [CASCADA_VEGA v{1} | CONTRATO 1 CAJERO COBRADO EN TRANCA SHORT]\n" +
                                                            "¡PUM, ADIÓS! Sprint Bonus alcanzado en {2:F2}. Ganancia de Contrato 1 (+${3:F2} USD) sellada en el banco.\n" +
                                                            "Quedan {4} contratos en juego cayendo hacia Techos de Cemento.\n" +
                                                            "****************************************************************************************",
                                            Time[0], STRATEGY_VERSION, Close[0], actualGain, remainingAfterC1));
                                        if (ActivateRatchetGlobalBreakEven(MarketPosition.Short, entryPrice, c1GainTicks, remainingAfterC1, "Ratchet_Short"))
                                            return;
                                    }
                                    else if (currentAce == AceType.As3_Ratchet && activeTradeContracts >= 2 && ratchetC1Exited)
                                    {
                                        // Contrato 1 ya cobró; los contratos restantes siguen hacia sus Techos de Cemento
                                    }
                                    else
                                    {
                                        ExitShort("Exit_Tranca_TP_Bonus", exitSignal);
                                        double actualGain = (entryPrice - Close[0]) * dollarsPerPoint;
                                        Print(string.Format("****************************************************************************************\n" +
                                                            "{0} - [CASCADA_VEGA v10.0 | ¡PUM, ADIÓS! SPRINT BONUS CORONADO]\n" +
                                                            "¡GROSERÍA TOTAL! Alcanzó el TP Bonus en {1:F2}. Ganancia de +${2:F2} USD asegurada.\n" +
                                                            "Escalón {3} superado con creces. ¡Dinero blindado en la caja fuerte!\n" +
                                                            "****************************************************************************************",
                                            Time[0], Close[0], actualGain, nextTierTarget));
                                        return;
                                    }
                                }

                                // B) RETROCESO DETENIDO EN SECO POR LA TRANCA DE ADAMANTIUM
                                // CERO AUTODISPARO: En la misma barra donde se armó solo salimos si Close[0] sube sobre la tranca;
                                // en barras posteriores evaluamos si High[0] toca o perfora la tranca.
                                bool retrocesoConfirmadoShort = (Close[0] >= trancaPrice) || (CurrentBar > trancaArmedBar && High[0] >= trancaPrice);

                                if (retrocesoConfirmadoShort)
                                {
                                    if (currentAce == AceType.As3_Ratchet)
                                    {
                                        // En Ratchet v8.0: La Tranca Universal SOLO liquida el Contrato 1 si aún no ha salido
                                        if (!ratchetC1Exited && activeTradeContracts >= 1)
                                        {
                                            ratchetC1Exited = true;
                                            ExitShort(1, "Exit_Ratchet_C1_Tranca", exitSignal);
                                            int remainingAfterC1 = Math.Max(0, currentQty - 1);
                                            activeTradeContracts = remainingAfterC1;
                                            double c1GainTicks = Math.Max(1.0, (entryPrice - Close[0]) / TickSize);
                                            double actualGain = (entryPrice - Close[0]) * (1 * Instrument.MasterInstrument.PointValue);
                                            Print(string.Format("****************************************************************************************\n" +
                                                                "{0} - [CASCADA_VEGA v{1} | CONTRATO 1 CAJERO COBRADO EN TRANCA POR RETROCESO SHORT]\n" +
                                                                "Tranca de Adamantium tocó retroceso en {2:F2}. Contrato 1 liquidado con ganancia (+${3:F2} USD).\n" +
                                                                "Contratos restantes ({4}) continúan surfeando hacia Techos de Cemento estructurales.\n" +
                                                                "****************************************************************************************",
                                                Time[0], STRATEGY_VERSION, Close[0], actualGain, remainingAfterC1));
                                            if (ActivateRatchetGlobalBreakEven(MarketPosition.Short, entryPrice, c1GainTicks, remainingAfterC1, exitSignal))
                                                return;
                                        }
                                        // Si ratchetC1Exited ya es true, los contratos restantes NUNCA son liquidados por la Tranca de Retroceso
                                    }
                                    else
                                    {
                                        ExitShort("Exit_Tranca_Acero", exitSignal);
                                        double actualGain = (entryPrice - Close[0]) * dollarsPerPoint;
                                        Print(string.Format("****************************************************************************************\n" +
                                                            "{0} - [CASCADA_VEGA v10.0 | TRANCA DE ADAMANTIUM INDESTRUCTIBLE EJECUTADA]\n" +
                                                            "El mercado intentó retroceder pero chocó contra las Garras de Wolverine en {1:F2}.\n" +
                                                            "Trade liquidado con +${2:F2} USD netos garantizados. ¡Escalón {3} (${4:F2} USD) sellado para siempre!\n" +
                                                            "****************************************************************************************",
                                            Time[0], Close[0], actualGain, nextTierTarget, trancaMilestoneLevel > 0 ? trancaMilestoneLevel : effectiveAnchorMilestone));
                                        return;
                                    }
                                }
                            }
                        }
                    }
                }

                // --- AS 2: SOBB (SURFER OUT BIG BANDA - MONOCONTRATO QUIRÚRGICO CON OXÍGENO) ---
                if (currentAce == AceType.As2_SOBB)
                {
                    // 1. TOMA DE GANANCIAS / ACTIVACIÓN DE BREAK-EVEN (+10 TICKS)
                    if (!sobbLevel1Achieved && (currentGainTicks >= SobbTp1Ticks || peakGainTicks >= SobbTp1Ticks))
                    {
                        sobbLevel1Achieved = true;
                        Print(string.Format("{0} - [PAS - SOBB | ESCALÓN 1 SUPERADO] Ganancia: +{1:F1} tks. Stop protegido en BREAKEVEN -1tk ({2:F2}). ¡Riesgo CERO!",
                            Time[0], Math.Max(currentGainTicks, peakGainTicks), entryPrice - (1 * TickSize)));
                    }

                    // 2. GESTIÓN TRAS ALCANZAR BREAK-EVEN (NIVEL 1 SUPERADO):
                    if (sobbLevel1Achieved)
                    {
                        double bePrice = entryPrice - (1 * TickSize);

                        // A) Target de Expansión (+20 ticks = $250 ES / $25 MES)
                        if (currentGainTicks >= SobbTp2Ticks || peakGainTicks >= SobbTp2Ticks)
                        {
                            ExitShort("SOBB_Tp2_Expansion", "SOBB_Short");
                            Print(string.Format("{0} - [PAS - SOBB | TARGET EXPANSIÓN ALCANZADO] +{1} ticks (+${2:F2} USD). Victoria asegurada.",
                                Time[0], SobbTp2Ticks, (SobbTp2Ticks * TickSize * Instrument.MasterInstrument.PointValue)));
                            return;
                        }

                        // B) Salida por Ciclo Terminado (Repliegue real adentro de Banda Lower 3.5 tras ganar >= 14 ticks - SIN SUSTO DE TEMA 9)
                        if (peakGainTicks >= 14 && Close[0] > keltnerBig.Lower[0])
                        {
                            ExitShort("Exit_SOBB_CicloTerminado", "SOBB_Short");
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SOBB - CICLO TERMINADO REAL] Repliegue adentro de Lower 3.5 ({1:F2}). Salida a Mercado @ ~{2:F2} (+{3:F1} tks pico).",
                                Time[0], keltnerBig.Lower[0], Close[0], peakGainTicks));
                            return;
                        }

                        // C) Stop de Protección en Break-Even - 1 tick
                        if (Close[0] >= bePrice || High[0] >= bePrice)
                        {
                            ExitShort("SOBB_Stop_BE", "SOBB_Short");
                            Print(string.Format("{0} - [PAS - SOBB | SALIDA EN BREAKEVEN] Posición protegida cerrada en {1:F2} tras amague.",
                                Time[0], bePrice));
                            return;
                        }
                    }
                    // 3. STOP LOSS INICIAL ESTRUCTURAL CON OXÍGENO (ANTES DE TOCAR BREAK-EVEN):
                    else
                    {
                        // SL Estructural en Banda Pequeña Upper 1.75 con tope máximo de seguridad (SobbMaxSlTicks = 24 ticks = -$300 USD máx)
                        double structuralSl = keltnerSmall.Upper[0] + (2 * TickSize);
                        double maxSafeSl = entryPrice + (SobbMaxSlTicks * TickSize);
                        double slPrice = Math.Min(structuralSl, maxSafeSl);

                        if (Close[0] >= slPrice || High[0] >= slPrice)
                        {
                            ExitShort("SOBB_SL_Estructural", "SOBB_Short");
                            Print(string.Format("{0} - [PAS - SOBB | SL ESTRUCTURAL EJECUTADO] Precio perforó SL ({1:F2}) | Salida a Mercado @ ~{2:F2} (Riesgo acotado a 1 contrato).",
                                Time[0], slPrice, Close[0]));
                            return;
                        }
                    }

                    // Salida por Fin de Ciclo (EMA 200 corta banda superior 3.5 para SOBB)
                    if (ema200[0] >= keltnerBig.Upper[0])
                    {
                        ExitShort("Exit_SOBB_FinCiclo", "SOBB_Short");
                        Print(string.Format("{0} - [PAS - SOBB | FIN DE CICLO] EMA200 ({1:F2}) cortó Upper 3.5 ({2:F2}) | Cierre total a Mercado @ ~{3:F2}",
                            Time[0], ema200[0], keltnerBig.Upper[0], Close[0]));
                    }
                }
                // --- AS 3: RATCHET v9.0 (SWING SURFER 1/2/3 CONTRATOS - TECHOS DE CEMENTO + BE GLOBAL) ---
                else if (currentAce == AceType.As3_Ratchet)
                {
                    if (SyncRatchetCajeroAndOrders(MarketPosition.Short, entryPrice, currentQty, "Ratchet_Short"))
                        return;

                    double midline = keltnerBig.Midline[0];
                    double lowerSmall = keltnerSmall.Lower[0];
                    double lowerBig = keltnerBig.Lower[0];

                    // 1. DESCENSO DE TECHOS DE CEMENTO (ADAPTADO A LA ZONA DE NACIMIENTO)
                    if (ratchetStartingZone == 0)
                    {
                        // ZONA ALTA (>= Midline): Conquista progresiva estándar hacia abajo
                        if (ratchetPisoConquistado == 0 && High[0] <= (midline - (1 * TickSize)))
                        {
                            ratchetPisoConquistado = 1;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | TECHO 1 CONQUISTADO] Barra con despegue real bajo Línea Media ({1:F2} <= {2:F2} - 1tk). Techo de cemento armado en Línea Media.",
                                Time[0], High[0], midline));
                        }
                        if (ratchetPisoConquistado == 1 && High[0] <= (lowerSmall - (1 * TickSize)))
                        {
                            ratchetPisoConquistado = 2;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | TECHO 2 CONQUISTADO] Barra con despegue real bajo Lower 1.75 ({1:F2} <= {2:F2} - 1tk). Techo de cemento bajado a Banda Pequeña.",
                                Time[0], High[0], lowerSmall));
                        }
                        if (ratchetPisoConquistado == 2 && High[0] <= (lowerBig - (1 * TickSize)))
                        {
                            ratchetPisoConquistado = 3;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | TECHO 3 CONQUISTADO] Barra con despegue real bajo Lower 3.5 ({1:F2} <= {2:F2} - 1tk). Fuga exterior bajista hacia el abismo.",
                                Time[0], High[0], lowerBig));
                        }
                    }
                    else if (ratchetStartingZone == 1)
                    {
                        // ZONA MEDIA (Midline a Lower 1.75): SL inicial fijo sobre el Swing High.
                        // Solo baja a Techo 2 cuando conquiste la Banda Azul inferior con despegue.
                        if (ratchetPisoConquistado < 2 && High[0] <= (lowerSmall - (1 * TickSize)))
                        {
                            ratchetPisoConquistado = 2;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | TECHO 2 CONQUISTADO] Entrada Zona Media superó hacia abajo Lower 1.75 ({1:F2} <= {2:F2} - 1tk). Techo bajado a Banda Pequeña.",
                                Time[0], High[0], lowerSmall));
                        }
                        if (ratchetPisoConquistado == 2 && High[0] <= (lowerBig - (1 * TickSize)))
                        {
                            ratchetPisoConquistado = 3;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | TECHO 3 CONQUISTADO] Barra con despegue real bajo Lower 3.5 ({1:F2} <= {2:F2} - 1tk). Fuga exterior bajista hacia el abismo.",
                                Time[0], High[0], lowerBig));
                        }
                    }
                    else if (ratchetStartingZone == 2)
                    {
                        // MODO COHETE BAJISTA (< Lower 1.75): Techo inicial de resguardo es la LÍNEA MEDIA.
                        // No activa Techo 2 para evitar que la banda azul por encima del precio de venta actúe como trampa de salida.
                        // Solo baja a Techo 3 cuando una vela perfore con despegue Lower 3.5.
                        if (ratchetPisoConquistado < 3 && High[0] <= (lowerBig - (1 * TickSize)))
                        {
                            ratchetPisoConquistado = 3;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | TECHO 3 CONQUISTADO] Cohete bajista superó con despegue Lower 3.5 ({1:F2} <= {2:F2} - 1tk). Techo bajado a Banda Grande.",
                                Time[0], High[0], lowerBig));
                        }
                    }

                    // 1.1 LIQUIDACIÓN CONTRATO 2: EL FRANCOTIRADOR (Lower 3.5 - Offset ticks)
                    if (ratchetEntryQty >= 2 && !ratchetC2Exited)
                    {
                        double targetC2Price = lowerBig - (RatchetC2UpperBigOffsetTicks * TickSize);
                        if (Close[0] <= targetC2Price || Low[0] <= targetC2Price)
                        {
                            string c2FromSig = (ratchetEntryQty == 2 || (ratchetEntryQty >= 3 && RatchetModern3ContractsMode)) ? "Ratchet_Short_C2" : "Ratchet_Short";
                            if (currentQty >= 2)
                            {
                                ratchetC2Exited = true;
                                ExitShort(1, "Exit_Ratchet_C2_Lower35", c2FromSig);
                                activeTradeContracts = Math.Max(0, currentQty - 1);
                                Print(string.Format("{0} - [CASCADA_VEGA v{1} | CONTRATO 2 FRANCOTIRADOR LIQUIDADO] 1 contrato cobrado en el suelo de Lower 3.5 (-{2}tk) @ ~{3:F2}. Queda el Contrato 3 (Astronauta) en el abismo.",
                                    Time[0], STRATEGY_VERSION, RatchetC2UpperBigOffsetTicks, targetC2Price));
                            }
                            else if (currentQty == 1)
                            {
                                ratchetC2Exited = true;
                                ExitShort(1, "Exit_Ratchet_C2_Lower35", c2FromSig);
                                activeTradeContracts = 0;
                                Print(string.Format("{0} - [CASCADA_VEGA v{1} | CONTRATO 2 LIQUIDADO EN BANDA 3.5] Último contrato cobrado en el suelo de Lower 3.5 (-{2}tk) @ ~{3:F2}. ¡Ganancia en el banco sin flotar!",
                                    Time[0], STRATEGY_VERSION, RatchetC2UpperBigOffsetTicks, targetC2Price));
                                return;
                            }
                        }
                    }

                    // FASE 4: MODO AHOGO CEÑIDO / CLÍMAX PARABÓLICO (Exclusivo Modo 3 Contratos: Astronauta)
                    double ticksAfueraLowerBig = (lowerBig - Close[0]) / TickSize;
                    if (ratchetEntryQty >= 3 && !ratchetChokeActive && ticksAfueraLowerBig >= RatchetChokeOutsideTicks)
                    {
                        ratchetChokeActive = true;
                        Print(string.Format("{0} - [CASCADA_VEGA v10.0 | FASE 4 MODO AHOGO CORTOS ACTIVADO] Superó {1:F1} ticks fuera de Lower 3.5 ({2:F2}). Trailing ceñido a {3} ticks del Low activado.",
                            Time[0], ticksAfueraLowerBig, lowerBig, RatchetChicleTicks));
                    }

                    // 2. EJECUCIÓN DE SALIDAS (LIQUIDA TODOS LOS CONTRATOS RESTANTES SI SE PIERDE EL TECHO)
                    int barsInTradeShort = (ratchetEntryBar > 0) ? (CurrentBar - ratchetEntryBar) : 0;

                    // FASE 0.1: FRENO DE EMERGENCIA: ABORTO EN CUNA (ANTI-MUERTE SÚBITA v8.3)
                    // Si el trade apenas nació (2 a N barras) y el mercado se voltea con 2 velas verdes consecutivas sobre entrada y TEMA9 doblada:
                    // Abortamos de inmediato para cortar la pérdida a una fracción minúscula vs el SL inicial completo.
                    if (RatchetAbortoCunaEnabled && barsInTradeShort >= 2 && barsInTradeShort <= RatchetCunaMaxBars && !ratchetC1Exited && ratchetPisoConquistado == 0)
                    {
                        bool enPerdida = Close[0] > entryPrice;
                        bool dosVelasEnContra = (Close[0] > Open[0]) && (Close[1] > Open[1]);
                        bool temaDobladaEnContra = tema9[0] > tema9[1];

                        if (enPerdida && dosVelasEnContra && temaDobladaEnContra)
                        {
                            ratchetLongCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                            ratchetShortCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;

                            PrintAndBuffer(string.Format("*************************************************************************************************************\n" +
                                                "{0} - [CASCADA_VEGA v{7} | FRENO DE CUNA EJECUTADO (CORTO)] Barra {1} en posición. 2 velas verdes consecutivas sobre entrada ({2:F2} > {3:F2}) con TEMA9 doblada.\n" +
                                                ">>> Trade abortado a tiempo para recortar pérdida a solo {4:F2} pts ({5:F1} ticks) vs tope máx {6}tk.\n" +
                                                "*************************************************************************************************************",
                                Time[0], barsInTradeShort, Close[0], entryPrice, (Close[0] - entryPrice), (Close[0] - entryPrice) / TickSize, RatchetMaxSlTicks, STRATEGY_VERSION));
                            ExitShort(currentQty, "Exit_Ratchet_AbortoCuna", "");
                            return;
                        }
                    }

                    // FASE 0.3: ABORTO TEMPRANO POR SWING LOW PREMATURO (v7.0 - ACCIÓN DEL PRECIO PURA)
                    // Si alcanzamos la barra N (barsInTradeShort >= RatchetEarlySwingMaxBars, ej. 6) y C1 aún no ha salido:
                    // Verificamos el suelo Swing Low más reciente en la gráfica (puntos amarillos).
                    // Si el precio actual está por encima o tocando ese suelo (Close[0] >= thresholdPrice),
                    // significa que el precio fracasó en romper el suelo visible. ¡Salida inmediata para evitar pérdidas mayores!
                    if (RatchetEarlySwingAbortEnabled && barsInTradeShort >= RatchetEarlySwingMaxBars && !ratchetEarlySwingPassed && !ratchetC1Exited)
                    {
                        int strength = Math.Max(1, RatchetSwingStrength);
                        int swingLowBarAgo = swing4.SwingLowBar(0, 1, 60);
                        if (swingLowBarAgo >= 0)
                        {
                            double swingLowPrice = Low[swingLowBarAgo];
                            
                            // Relevancia: El swing se confirmó durante el trade (o justo en su gestación: swingLowBarAgo - strength <= barsInTradeShort),
                            // o es el suelo inmediato contra el que está chocando (a menos de 16 ticks por debajo de la entrada)
                            bool isRelevantFloor = (swingLowBarAgo - strength <= barsInTradeShort) || 
                                                  (swingLowPrice <= entryPrice && swingLowPrice >= entryPrice - (16 * TickSize));
                            
                            if (isRelevantFloor)
                            {
                                double thresholdPrice = swingLowPrice - (RatchetEarlySwingConfirmTicks * TickSize);
                                if (Close[0] >= thresholdPrice)
                                {
                                    ratchetLongCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                                    ratchetShortCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                                    PrintAndBuffer(string.Format("{0} - [CASCADA_VEGA v{8} | ABORTO TEMPRANO SWING PREMATURO SHORT] Barra {1} tras entrada. Suelo Swing Low en {2:F2} ({3}b atrás). Precio actual ({4:F2} >= {5:F2}) no logró perforarlo. Aborto ejecutado. Cuarentena de {6} barras activa hasta barra {7}.",
                                        Time[0], barsInTradeShort, swingLowPrice, swingLowBarAgo, Close[0], thresholdPrice, RatchetLossCooldownBars, ratchetShortCooldownUntilBar, STRATEGY_VERSION));
                                    ExitShort("Exit_Ratchet_SwingPrematuro", "");
                                    return;
                                }
                                else
                                {
                                    // La vela completica logró cerrar por debajo del suelo: ¡Prueba superada, dejamos correr el trade libremente!
                                    ratchetEarlySwingPassed = true;
                                    Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SWING TEMPRANO SUPERADO SHORT] Barra {1}. Precio ({2:F2} < {3:F2}) perforó el suelo. Prueba superada, trade continúa libre.",
                                        Time[0], barsInTradeShort, Close[0], thresholdPrice));
                                }
                            }
                            else
                            {
                                // No hay suelo reciente inmediato estorbando: Prueba superada
                                ratchetEarlySwingPassed = true;
                            }
                        }
                    }

                    // FASE 0.5: CHEQUEO DE SALUD DEL TRADE (HEALTH-CHECK TRAS N BARRAS - v7.0)
                    if (RatchetHealthCheckEnabled && barsInTradeShort >= RatchetHealthCheckBars && !ratchetC1Exited)
                    {
                        double currentPnlTicks = (entryPrice - Close[0]) / TickSize;
                        double normSlopeHealth = GetNormalizedSlope(keltnerBig.Midline);
                        if (currentPnlTicks <= RatchetHealthCheckMaxPnlTicks && normSlopeHealth >= 0)
                        {
                            ExitShort(currentQty, "Exit_Ratchet_Asfixia", "");
                            ratchetLongCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                            ratchetShortCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SALIDA ASFIXIA SHORT] Trade estancado ({1:F1} ticks PnL <= {2}tk tras {3} barras) y Pendiente Línea Media en contra ({4:F4} >= 0). Aborto de seguridad ejecutado. Cuarentena de {5} barras activa hasta barra {6}.",
                                Time[0], currentPnlTicks, RatchetHealthCheckMaxPnlTicks, barsInTradeShort, normSlopeHealth, RatchetLossCooldownBars, ratchetShortCooldownUntilBar));
                            return;
                        }
                    }

                    // A) Si Fase 4 Choke está activo: Salida ceñida a 4 ticks del Low extremo
                    if (ratchetChokeActive)
                    {
                        double chokeSl = lowestPriceSinceEntry + (RatchetChicleTicks * TickSize);
                        if (Close[0] >= chokeSl || High[0] >= chokeSl)
                        {
                            ExitShort(currentQty, "Exit_Ratchet_Choke4tk", "");
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SALIDA CHOKE PARABÓLICO CORTOS] Liquidado en el fondo @ ~{1:F2} (Valle: {2:F2} | Trailing {3}tk). ¡Grosería de trade!",
                                Time[0], Close[0], lowestPriceSinceEntry, RatchetChicleTicks));
                            return;
                        }
                    }
                    // B) Si Techo 3 está conquistado (Banda Grande Lower 3.5): Salida si una barra completa flota arriba de Lower 3.5
                    else if (ratchetPisoConquistado == 3)
                    {
                        if (Low[0] > lowerBig)
                        {
                            ExitShort(currentQty, "Exit_Ratchet_TechoLower35", "");
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SALIDA TECHO 3 LOWER 3.5] Barra completica perforó Lower 3.5 hacia arriba ({1:F2} > {2:F2}). Ganancia estelar embolsillada.",
                                Time[0], Low[0], lowerBig));
                            return;
                        }
                    }
                    // C) Si Techo 2 está conquistado (Banda Pequeña Lower 1.75 - Gestión Dinámica v7.0):
                    else if (ratchetPisoConquistado == 2)
                    {
                        double normSlope = GetNormalizedSlope(keltnerBig.Midline);
                        // Si la Línea Media tiene pendiente a favor (< 0): Techo de resguardo en Línea Media (oxígeno estructural)
                        if (normSlope < 0)
                        {
                            if (Low[0] > midline)
                            {
                                ExitShort(currentQty, "Exit_Ratchet_TechoMidline", "");
                                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SALIDA TECHO 2 LÍNEA MEDIA] Pendiente bajista ({1:F4} < 0). Barra perforó Línea Media ({2:F2} > {3:F2}). Resguardo en Línea Media.",
                                    Time[0], normSlope, Low[0], midline));
                                return;
                            }
                        }
                        else
                        {
                            // Si la Línea Media es plana o contraria (>= 0): Techo ceñido detrasito de Lower 1.75 (asegura tramo inferior)
                            if (Low[0] > lowerSmall)
                            {
                                ExitShort(currentQty, "Exit_Ratchet_TechoLower175", "");
                                Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SALIDA TECHO 2 LOWER 1.75] Pendiente plana o contraria ({1:F4} >= 0). Barra perforó Lower 1.75 ({2:F2} > {3:F2}). Tramo inferior asegurado.",
                                    Time[0], normSlope, Low[0], lowerSmall));
                                return;
                            }
                        }
                    }
                    // D) Si Techo 1 está conquistado (Línea Media), O si Nació en Modo Cohete Bajista (ratchetStartingZone == 2):
                    // Salida si una barra completa cruza todita hacia arriba de la Línea Media (Low[0] > midline)
                    else if (ratchetPisoConquistado == 1 || ratchetStartingZone == 2)
                    {
                        if (Low[0] > midline)
                        {
                            ExitShort(currentQty, "Exit_Ratchet_TechoMidline", "");
                            if (Close[0] >= entryPrice)
                            {
                                ratchetLongCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                                ratchetShortCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                            }
                            Print(string.Format("{0} - [CASCADA_VEGA v10.0 | SALIDA TECHO LÍNEA MEDIA] Barra completa perforó Línea Media hacia arriba ({1:F2} > {2:F2}). Contratos restantes protegidos en Línea Media.",
                                Time[0], Low[0], midline));
                            return;
                        }
                    }
                    // E) Si no ha conquistado ningún techo (Fase 0): Stop Loss inicial o Break-Even Global con Colchón tras cobrar C1 (v9.0)
                    else
                    {
                        double effectiveInitialSl = (ratchetCurrentStopPrice > 0) ? ratchetCurrentStopPrice : Math.Min(ratchetInitialSlPrice, entryPrice + (RatchetMaxSlTicks * TickSize));
                        if (Close[0] >= effectiveInitialSl || High[0] >= effectiveInitialSl)
                        {
                            ExitShort(currentQty, "Exit_Ratchet_SlInicial", "");
                            if (!ratchetGlobalBeActivated)
                            {
                                ratchetLongCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                                ratchetShortCooldownUntilBar = CurrentBar + RatchetLossCooldownBars;
                            }
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | {2} EJECUTADO SHORT] Precio perforó SL ({3:F2}). Salida de seguridad controlada.",
                                Time[0], STRATEGY_VERSION, ratchetGlobalBeActivated ? "BE GLOBAL" : "SL INICIAL", effectiveInitialSl));
                            return;
                        }
                    }
                }
                // --- GESTIÓN AS 1: ZONA 1 (ESCALONAMIENTO 3 FASES CON RUNNER AHOGO + MIDLINE SL) ---
                else if (currentAce == AceType.As1_Zona1_100Bar)
                {
                    double maxProfitTicks = (entryPrice - lowestPriceSinceEntry) / TickSize;

                    // Si estamos operando con 1 solo contrato (por desescalado tras pérdida o regla de piso):
                    if (activeTradeContracts == 1)
                    {
                        // Target pasivo de +8 ticks
                        if (maxProfitTicks >= Zone1Tp1Ticks || currentGainTicks >= Zone1Tp1Ticks)
                        {
                            ExitShort("Z1_Mono_Tp", "Z1-100Bar_Short");
                            Print(string.Format("{0} - [PAS - Z1-100B | MONOCONTRATO TP COBRADO] +{1} ticks (+${2:F2}). ¡Ganancia asegurada!",
                                Time[0], Zone1Tp1Ticks, Zone1Tp1Ticks * TickSize * Instrument.MasterInstrument.PointValue));
                            return;
                        }

                        // Stop Loss en Línea Media con TOPE MÁXIMO de seguridad de 14 ticks:
                        double naturalSl = keltnerBig.Midline[0] + (SlOffsetTicks * TickSize);
                        double slPrice = Math.Min(naturalSl, entryPrice + (14 * TickSize));

                        if (Close[0] >= slPrice || High[0] >= slPrice)
                        {
                            ExitShort("Z1_Mono_SL", "Z1-100Bar_Short");
                            Print(string.Format("{0} - [PAS - Z1-100B | MONOCONTRATO SL EJECUTADO] Precio perforó SL ({1:F2}) | Salida a Mercado @ ~{2:F2}",
                                Time[0], slPrice, Close[0]));
                            return;
                        }
                    }
                    else
                    {
                        // MULTICONTRATO (2 o 3 contratos)
                        // CONTRATO 1: Target Límite pasivo a +8 ticks (Zone1Tp1Ticks) ejecutado o detectado
                        if (!z1C1Achieved && (currentQty < activeTradeContracts || maxProfitTicks >= Zone1Tp1Ticks || currentGainTicks >= Zone1Tp1Ticks))
                        {
                            z1C1Achieved = true;
                            if (currentQty >= 3)
                            {
                                ExitShort(1, "Z1_C1_Tp8", "Z1-100Bar_Short");
                            }
                            Print(string.Format("{0} - [PAS - Z1-100B | FASE 1 SUPERADA] C1 ejecutado a +{1} ticks (+${2:F2}). Stop blindado en BREAKEVEN -1tk ({3:F2}). ¡Riesgo CERO!",
                                Time[0], Zone1Tp1Ticks, Zone1Tp1Ticks * TickSize * Instrument.MasterInstrument.PointValue, entryPrice - (1 * TickSize)));
                        }

                        // CONTRATO 2: Target Límite pasivo a +16 ticks (Zone1Tp2Ticks) ejecutado o detectado
                        if (z1C1Achieved && !z1C2Achieved && (currentQty <= 1 || maxProfitTicks >= Zone1Tp2Ticks || currentGainTicks >= Zone1Tp2Ticks))
                        {
                            z1C2Achieved = true;
                            z1ChokeActive = true;
                            if (currentQty >= 2)
                            {
                                ExitShort(1, "Z1_C2_Tp16", "Z1-100Bar_Short");
                            }
                            Print(string.Format("{0} - [PAS - Z1-100B | FASE 2 SUPERADA] C2 cobrado a +{1} ticks (+${2:F2}). Contrato 3 Runner en MODO AHOGO a {3} ticks del Low.",
                                Time[0], Zone1Tp2Ticks, Zone1Tp2Ticks * TickSize * Instrument.MasterInstrument.PointValue, Zone1ChokeTicks));
                        }

                        // CONTRATO 3 (RUNNER): Modo Ahogo a 8 ticks del pico (Zone1ChokeTicks)
                        if (z1ChokeActive || (z1C1Achieved && z1C2Achieved))
                        {
                            double chokeSl = lowestPriceSinceEntry + (Zone1ChokeTicks * TickSize);
                            if (Close[0] >= chokeSl || High[0] >= chokeSl)
                            {
                                ExitShort("Z1_C3_RunnerAhogo", "Z1-100Bar_Short");
                                Print(string.Format("{0} - [PAS - Z1-100B | RUNNER AHOGADO EN EL PISO] Salida a Mercado @ ~{1:F2} (Piso: {2:F2}). ¡Ganancia máxima asegurada!",
                                    Time[0], Close[0], lowestPriceSinceEntry));
                            }
                        }
                        // Stop de Resguardo tras cobrar C1: BreakEven - 1 tick
                        else if (z1C1Achieved)
                        {
                            double bePrice = entryPrice - (1 * TickSize);
                            if (Close[0] >= bePrice || High[0] >= bePrice)
                            {
                                ExitShort("Z1_Stop_BE", "Z1-100Bar_Short");
                                Print(string.Format("{0} - [PAS - Z1-100B | SALIDA EN BREAKEVEN] Posición restante protegida en {1:F2}. Salida sin pérdida.",
                                    Time[0], bePrice));
                            }
                        }
                        // Stop Inicial antes de C1 (Línea Media con TOPE DE 14 TICKS):
                        else
                        {
                            double naturalSl = keltnerBig.Midline[0] + (SlOffsetTicks * TickSize);
                            double slPrice = Math.Min(naturalSl, entryPrice + (14 * TickSize));

                            if (Close[0] >= slPrice || High[0] >= slPrice)
                            {
                                ExitShort("SL_Midline_Zona1", "Z1-100Bar_Short");
                                Print(string.Format("{0} - [PAS - Z1-100B | SL MIDLINE] Precio tocó Midline ({1:F2}) | Salida a Mercado @ ~{2:F2}",
                                    Time[0], slPrice, Close[0]));
                            }
                        }
                    }
                }
                // --- GESTIÓN AS 5: EXTREMO A EXTREMO (1 CONTRATO) SHORT ---
                else if (currentAce == AceType.As5_ExtremoExtremo)
                {
                    string sig = "Extremo_Short";
                    double midline = keltnerBig.Midline[0];
                    double lowerSmall = keltnerSmall.Lower[0];
                    double lowerBig = keltnerBig.Lower[0];

                    // A) Stop Loss activo (broker + cierre Close[0])
                    if (extremoCurrentStopPrice > 0)
                    {
                        bool touchedLater = (extremoBeActivated && CurrentBar > extremoBeArmedBar && High[0] >= extremoCurrentStopPrice);
                        if (Close[0] >= extremoCurrentStopPrice || touchedLater)
                        {
                            string exitLabel = extremoBeActivated ? "Exit_Extremo_BE" : "Exit_Extremo_SL";
                            if (!extremoBeActivated)
                                extremoCooldownUntilBar = CurrentBar + ExtremoCooldownBars;
                            ExitShort(1, exitLabel, sig);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | {2} SHORT] Salida en {3:F2}.",
                                Time[0], STRATEGY_VERSION, exitLabel, extremoCurrentStopPrice));
                            return;
                        }
                    }

                    // B) Break-Even protector (-2tk) al tocar Línea Blanca (Midline)
                    if (ExtremoMoveBeAtMidline && !extremoBeActivated && CurrentBar > entryBarGlobal && (Low[0] <= midline || Close[0] <= midline))
                    {
                        double bePrice = Instrument.MasterInstrument.RoundToTickSize(entryPrice - (2 * TickSize));
                        if (extremoCurrentStopPrice <= 0 || bePrice < extremoCurrentStopPrice)
                        {
                            extremoBeActivated = true;
                            extremoBeArmedBar = CurrentBar;
                            extremoCurrentStopPrice = bePrice;
                            SetStopLoss(sig, CalculationMode.Price, extremoCurrentStopPrice, false);
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | AS 5 BE+2tk EN MIDLINE SHORT] SL movido a {2:F2}.",
                                Time[0], STRATEGY_VERSION, extremoCurrentStopPrice));
                        }
                    }

                    // C) Take Profit o Choke 4tk en banda opuesta
                    if (ExtremoTargetMode == ExtremoTargetModeEnum.Banda35_Choke4tk)
                    {
                        double triggerBand = lowerBig - (ExtremoTargetOffsetTicks * TickSize);
                        if (!extremoChokeActive && (lowerBig - Close[0]) / TickSize >= RatchetChokeOutsideTicks)
                        {
                            extremoChokeActive = true;
                            Print(string.Format("{0} - [CASCADA_VEGA v{1} | AS 5 CHOKE 4tk ACTIVADO SHORT] Perforó Lower 3.5.",
                                Time[0], STRATEGY_VERSION));
                        }
                        if (extremoChokeActive)
                        {
                            double chokeSl = lowestPriceSinceEntry + (RatchetChicleTicks * TickSize);
                            if (Close[0] >= chokeSl || High[0] >= chokeSl)
                            {
                                ExitShort(1, "Exit_Extremo_Choke4tk", sig);
                                return;
                            }
                        }
                        else if (Close[0] <= triggerBand)
                        {
                            double lockCeiling = Instrument.MasterInstrument.RoundToTickSize(triggerBand + (RatchetChicleTicks * TickSize));
                            if (extremoCurrentStopPrice <= 0 || lockCeiling < extremoCurrentStopPrice)
                            {
                                extremoBeActivated = true;
                                extremoBeArmedBar = CurrentBar;
                                extremoCurrentStopPrice = lockCeiling;
                                SetStopLoss(sig, CalculationMode.Price, extremoCurrentStopPrice, false);
                            }
                        }
                    }
                    else
                    {
                        double rawTarget = (ExtremoTargetMode == ExtremoTargetModeEnum.Banda175Opuesta)
                            ? lowerSmall
                            : (lowerBig - (ExtremoTargetOffsetTicks * TickSize));
                        double dynTarget = Instrument.MasterInstrument.RoundToTickSize(rawTarget);
                        string exitSig = (ExtremoTargetMode == ExtremoTargetModeEnum.Banda175Opuesta) ? "Exit_Extremo_Band175" : "Exit_Extremo_Band35";
                        if (Close[0] <= dynTarget)
                        {
                            ExitShort(1, exitSig, sig);
                            return;
                        }
                        ExitShortLimit(1, dynTarget, exitSig, sig);
                    }
                }
                // --- GESTIÓN AS 4: CASCADA SURFER MONOCONTRATO v14.4 (FRANCO-TIRADOR T1 / CLÍMAX RATCHET T2+ / TRAILING BANDA 1.75 CLOSE[0]) ---
                else if (currentAce == AceType.As4_Cascada50)
                {
                    // Evitamos salida prematura en la vela exacta de ejecución
                    if (CurrentBar <= entryBarGlobal) return;

                    double lowerBigBand   = keltnerBig.Lower[0];
                    double lowerSmallBand = keltnerSmall.Lower[0];
                    double midline        = keltnerBig.Midline[0];

                    // =========================================================================
                    // INJERTO FRANCO-TIRADOR TRADE 1 (v14.4) vs CLÍMAX RATCHET TRADES POSTERIORES
                    // =========================================================================
                    bool isFirstTradeOfDay = (GetTodayClosedTradesCount() == 0);

                    // --- CASO A: TRADE 1 CON TAKE PROFIT FIJO DE FRANCO-TIRADOR ---
                    if (UseT1FixedTp && isFirstTradeOfDay)
                    {
                        double effectiveT1FixedTpDollars = T1FixedTpDollars;
                        double t1TpTicks = Math.Round(effectiveT1FixedTpDollars / (activeTradeContracts * Instrument.MasterInstrument.PointValue * TickSize));
                        double t1TargetPrice = Instrument.MasterInstrument.RoundToTickSize(entryPrice - (t1TpTicks * TickSize));

                        // Orden Limit pasiva en el libro: exige llenado al precio exacto del blanco institucional o mejor
                        ExitShortLimit(activeTradeContracts, t1TargetPrice, "Exit_T1_TP_FrancoTirador", "Cascada50_Short");
                    }
                    // --- CASO B: TRADES 2 EN ADELANTE (CLÍMAX RATCHET ASFIXIANTE) ---
                    else if (UseClimaxRatchet)
                    {
                        double currentGainTicksShort = (entryPrice - Low[0]) / TickSize;
                        double currentGainDollarsShort = currentGainTicksShort * (activeTradeContracts * Instrument.MasterInstrument.PointValue * TickSize);
                        double effectiveClimaxTriggerDollars = ClimaxTriggerDollars;

                        if (!isClimaxRatchetActive)
                        {
                            // Clímax se activa ÚNICA Y EXCLUSIVAMENTE al alcanzar la meta de dinero ($400 ES / $40 MES)
                            if (currentGainDollarsShort >= effectiveClimaxTriggerDollars)
                            {
                                isClimaxRatchetActive = true;
                                climaxPeakPrice = Low[0];
                                Print(string.Format("{0} - [PAS v14.4 | CLÍMAX ACTIVADO EN CORTO] Ganancia Flotante alcanzó {1:C2} (Meta {2:C2}). Ratchet con respiro de {3} ticks activado.",
                                    Time[0], currentGainDollarsShort, effectiveClimaxTriggerDollars, ClimaxRatchetOffsetTicks));
                            }
                        }

                        if (isClimaxRatchetActive)
                        {
                            climaxPeakPrice = Math.Min(climaxPeakPrice, Low[0]);
                            double climaxSlPrice = Instrument.MasterInstrument.RoundToTickSize(climaxPeakPrice + (ClimaxRatchetOffsetTicks * TickSize));

                            if (Close[0] >= climaxSlPrice || High[0] >= climaxSlPrice)
                            {
                                ExitShort("Exit_Cascada_ClimaxRatchet", "Cascada50_Short");
                                double closedProfit = (entryPrice - Close[0]) * Instrument.MasterInstrument.PointValue;
                                Print(string.Format("{0} - [PAS v14.4 | CORTO COBRADO POR CLÍMAX RATCHET] Salida @ ~{1:F2} (Piso Ratchet @ {2:F2}, Piso Pico @ {3:F2}, Respiro {4}tk) | PnL: {5:C2}",
                                    Time[0], Close[0], climaxSlPrice, climaxPeakPrice, ClimaxRatchetOffsetTicks, closedProfit));
                                return;
                            }
                        }
                    }

                    // Solo se activa si la vela está COMPLETAMENTE AFUERA de la Banda Grande 3.5 (techo de vela por debajo del suelo 3.5)
                    if (High[0] < lowerBigBand)
                    {
                        cascadaReachedOutsideBigBand = true;
                    }

                    // FASE 1: Trailing en Banda Pequeña 1.75 (Línea Azul) SOLO si ya rompió la Banda Grande 3.5
                    if (cascadaReachedOutsideBigBand)
                    {
                        // En Corto: la banda trailing es lowerSmallBand con respiro hacia arriba (CascadaBandOffsetTicks)
                        double bandSl = Instrument.MasterInstrument.RoundToTickSize(lowerSmallBand + (CascadaBandOffsetTicks * TickSize));
                        bool shouldExit = CascadaExitOnCloseOnly ? (Close[0] >= bandSl) : (Close[0] >= bandSl || High[0] >= bandSl);

                        if (shouldExit)
                        {
                            ExitShort("Exit_Cascada_Banda175", "Cascada50_Short");
                            double closedProfit = (entryPrice - Close[0]) * Instrument.MasterInstrument.PointValue;
                            Print(string.Format("{0} - [PAS v14.2 | CORTO CERRADO EN BANDA 1.75 (LÍNEA AZUL)] Vela {1} Banda 1.75 ({2:F2} con respiro {3}tk, SL @ {4:F2}) tras romper Banda Grande 3.5 | Salida @ ~{5:F2} (PnL estimado: {6:C2}).",
                                Time[0], (CascadaExitOnCloseOnly ? string.Format("CERRÓ @ {0:F2} >=", Close[0]) : "tocó/perforó"), lowerSmallBand, CascadaBandOffsetTicks, bandSl, Close[0], closedProfit));
                            return;
                        }
                    }
                    // FASE 2: Stop Loss en Línea Media si aún no ha salido de la Banda Grande 3.5
                    else
                    {
                        double midlineSl = Instrument.MasterInstrument.RoundToTickSize(midline + (2 * TickSize));
                        double maxSafeSl = entryPrice + (CascadaMaxSlTicks * TickSize);
                        double dynamicSl = Math.Min(midlineSl, maxSafeSl);

                        if (Close[0] >= dynamicSl || High[0] >= dynamicSl)
                        {
                            ExitShort("SL_Midline_Cascada", "Cascada50_Short");
                            double closedLoss = (entryPrice - Close[0]) * Instrument.MasterInstrument.PointValue;
                            Print(string.Format("{0} - [PAS v14.2 | CORTO CERRADO POR SL LÍNEA MEDIA] Precio perforó Midline ({1:F2}) | Salida a Mercado @ ~{2:F2} | PnL: {3:C2}",
                                Time[0], dynamicSl, Close[0], closedLoss));
                            return;
                        }
                    }
                }
            }
        }

        private void LiquidateAllMarket(string reason)
        {
            if (Position.MarketPosition == MarketPosition.Long)
                ExitLong(reason, "");
            else if (Position.MarketPosition == MarketPosition.Short)
                ExitShort(reason, "");
        }

        private void ResetAllTradeCounters()
        {
            currentAce = AceType.None;
            z1LongArmed = false;
            z1ShortArmed = false;
            z1WaitingForMidlineLong = false;
            z1MidlineCountdownLong = 0;
            z1WaitingForMidlineShort = false;
            z1MidlineCountdownShort = 0;
            z1C1Achieved = false;
            z1C2Achieved = false;
            z1ChokeActive = false;
            sobbArmedLong = false;
            sobbArmedShort = false;
            sobbHasFloatedLong = false;
            sobbHasFloatedShort = false;
            sobbFloatingBarsCountLong = 0;
            sobbFloatingBarsCountShort = 0;
            sobbLevel1Achieved = false;
            sobbLevel2Achieved = false;
            sobbLevel3ChokeActive = false;

            ratchetPisoConquistado = 0;
            ratchetChokeActive = false;
            ratchetC1Exited = false;
            ratchetC2Exited = false;
            ratchetStartingZone = 0;
            ratchetEntryQty = 0;
            ratchetCajeroTpPrice = 0.0;
            ratchetCurrentStopPrice = 0.0;
            extremoCurrentStopPrice = 0.0;
            extremoBeActivated = false;
            extremoBeArmedBar = -1;
            extremoChokeActive = false;
            ratchetGlobalBeActivated = false;
            ratchetWait5LongArmed = false;
            ratchetWait5ShortArmed = false;

            extremoCurrentStopPrice = 0.0;
            extremoBeActivated = false;
            extremoBeArmedBar = -1;
            extremoChokeActive = false;
            extremoWait5LongArmed = false;
            extremoWait5ShortArmed = false;

            cascadaC1Achieved = false;
            cascadaC2Achieved = false;
            cascadaChokeActive = false;
            isCascadaLockActive = false;
            cascadaEnteredOutside = false;
            cascadaOutsideInitialSl = 0.0;
            cascadaReachedOutsideBigBand = false;
            entryBarGlobal = -1;

            trancaActive = false;
            trancaPrice = 0.0;
            trancaBonusPrice = 0.0;
            trancaMilestoneLevel = 0.0;
            trancaArmedBar = -1;

            isClimaxRatchetActive = false;
            climaxPeakPrice = 0.0;

            highestPriceSinceEntry = 0.0;
            lowestPriceSinceEntry = double.MaxValue;
        }

        #endregion

        #region Control de Cierre de Posición y Estadísticas Diarias
        protected override void OnPositionUpdate(Position position, double averagePrice, int quantity, MarketPosition marketPosition)
        {
            if (marketPosition == MarketPosition.Flat)
            {
                // Sincronización inmediata de contratos cerrados, strikes y cálculo de pisos
                SyncTradesAndStrikes();
                UpdateDailyPnLAndFloors();

                // Verificación de corte a las 12:00 PM si el trade que acaba de cerrar ocurrió después de las 12:00 PM (Apagado Estricto de Mediodía v7.0)
                if (UseDailyManagement && UseTier1LunchCutoff && !isDailyLocked)
                {
                    int timeNow = ToTime(Time[0]);
                    if (timeNow >= Tier1CutoffTime)
                    {
                        isDailyLocked = true;
                        dailyLockReason = string.Format("CORTE DE OPERATIVA A LAS 12:00 PM TRAS CIERRE (PnL ${0:F2})", dailyRealizedPnL);
                        Print(string.Format("****************************************************************************************\n" +
                                           "{0} - [ESCUDO DIARIO | CORTE A LAS 12:00 PM TRAS CIERRE DE TRADE] Trade cerrado después de las 12:00 PM EST ({1}).\n" +
                                           "PnL Diario Realizado: ${2:F2} USD (Zona {3}). ¡APAGANDO OPERATIVA POR EL RESTO DEL DÍA!\n" +
                                           "****************************************************************************************",
                            Time[0], timeNow, dailyRealizedPnL, currentDailyTier == 3 ? "Modo Dulce" : (currentDailyTier == 2 ? "Escalón 2" : (currentDailyTier == 1 ? "Escalón 1" : "Base"))));
                    }
                }

                // Si se cerró Cascada, reseteo de contadores de fondo
                if (currentAce == AceType.As4_Cascada50)
                {
                    barsCascadaShortCount = 0;
                    barsCascadaLongCount = 0;
                }

                ResetAllTradeCounters();
            }
        }

        private void SyncTradesAndStrikes()
        {
            if (Position.MarketPosition == MarketPosition.Flat && SystemPerformance != null && SystemPerformance.AllTrades != null && SystemPerformance.AllTrades.Count > lastReportedTradeCount)
            {
                int newTradesCount = SystemPerformance.AllTrades.Count - lastReportedTradeCount;
                double sessionTradesProfit = 0.0;

                for (int i = SystemPerformance.AllTrades.Count - newTradesCount; i < SystemPerformance.AllTrades.Count; i++)
                {
                    Trade trade = SystemPerformance.AllTrades[i];
                    double netProfit = trade.ProfitCurrency;
                    sessionTradesProfit += netProfit;

                    if (trade.Entry != null && trade.Entry.Name.IndexOf("Cascada", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        cascadaLastExitBar = CurrentBar;
                        double effectiveBigWinThreshold = CascadaBigWinThresholdDollars;

                        // 1. CUARENTENA DE SACIEDAD: Si la ganancia neta en bolsillo >= $180 USD ($18 MES)
                        if (netProfit >= effectiveBigWinThreshold)
                        {
                            cascadaHasWonToday = true;
                            cascadaQuarantineEndTime = trade.Exit.Time.AddMinutes(CascadaQuarantineMinutes);
                            cascadaSecondChanceLongAvailable = false;
                            cascadaSecondChanceShortAvailable = false;
                            soundQuarantineEndPlayed = false; // Permite que suene el rearme al vencer la cuarentena
                            PlayStrategySound(SoundQuarantineStart);
                            Print(string.Format("****************************************************************************************\n" +
                                                "{0} - [PAS v14.2 - Cascada | ¡QUIETO EN PRIMERA! CUARENTENA DE SACIEDAD ACTIVADA]\n" +
                                                "¡Qué grosería de trade! Ganamos +{1:C2} netos en el bolsillo (>= {2:C2} meta de saciedad).\n" +
                                                "Gatillo de Cascada congelado por {3} minutos (hasta las {4:HH:mm:ss} EST). CERO reintentos.\n" +
                                                "****************************************************************************************",
                                trade.Exit.Time, netProfit, effectiveBigWinThreshold, CascadaQuarantineMinutes, cascadaQuarantineEndTime));
                        }
                        // 2. REINTENTO QUIRÚRGICO (SEGUNDO BOLETO CON ENFRIAMIENTO >= 5 BARRAS):
                        // Si el trade cerró sin alcanzar los $180 USD (por ejemplo mecha en Banda 1.75 o SL Línea Media),
                        // se habilita 1 reintento para este ciclo, requiriendo esperar al menos 5 barras de enfriamiento.
                        else
                        {
                            if (trade.Entry.MarketPosition == MarketPosition.Long && !cascadaSecondChanceLongUsed)
                            {
                                cascadaSecondChanceLongAvailable = true;
                                Print(string.Format("{0} - [PAS v14.2 - Cascada | 2DO BOLETO DISPONIBLE - LARGO] Trade cerró con PnL {1:C2} (< {2:C2}). Enfriamiento activo de 5 barras. Si la tendencia sigue viva, se autoriza 1 reintento.",
                                    trade.Exit.Time, netProfit, effectiveBigWinThreshold));
                            }
                            else if (trade.Entry.MarketPosition == MarketPosition.Short && !cascadaSecondChanceShortUsed)
                            {
                                cascadaSecondChanceShortAvailable = true;
                                Print(string.Format("{0} - [PAS v14.2 - Cascada | 2DO BOLETO DISPONIBLE - CORTO] Trade cerró con PnL {1:C2} (< {2:C2}). Enfriamiento activo de 5 barras. Si la tendencia sigue viva, se autoriza 1 reintento.",
                                    trade.Exit.Time, netProfit, effectiveBigWinThreshold));
                            }
                        }
                    }

                    if (trade.Entry != null && trade.Entry.Name.IndexOf("Ratchet", StringComparison.OrdinalIgnoreCase) >= 0 && netProfit < 0)
                    {
                        // Si el Stop Real Broker cerró intra-vela en pérdida antes de OnBarUpdate, aseguramos el enfriamiento de 40 barras
                        ratchetLongCooldownUntilBar = Math.Max(ratchetLongCooldownUntilBar, CurrentBar + RatchetLossCooldownBars);
                        ratchetShortCooldownUntilBar = Math.Max(ratchetShortCooldownUntilBar, CurrentBar + RatchetLossCooldownBars);
                    }
                    else if (trade.Entry != null && trade.Entry.Name.IndexOf("Extremo", StringComparison.OrdinalIgnoreCase) >= 0 && netProfit < 0)
                    {
                        extremoCooldownUntilBar = Math.Max(extremoCooldownUntilBar, CurrentBar + ExtremoCooldownBars);
                    }

                    PrintAndBuffer(string.Format("{0} - [PAS | CONTRATO CERRADO] Salida: {1} | PnL Contrato: {2:C2} | PnL Diario Acumulado: {3:C2}",
                        trade.Exit.Time, trade.Exit.Name, netProfit, dailyRealizedPnL));
                }

                lastReportedTradeCount = SystemPerformance.AllTrades.Count;

                // REGLA DE 3 STRIKES POR OPERACIÓN GLOBAL (CICLO FLAT -> FLAT):
                // Evaluamos el resultado neto combinado de todos los contratos de esta operación completa
                if (sessionTradesProfit < 0)
                {
                    consecutiveLosses++;
                    PrintAndBuffer(string.Format("{0} - [PAS | STRIKE REGISTRADO] Operación global cerrada con pérdida neta ({1:C2}). Strikes consecutivos: {2}/{3}",
                        Time[0], sessionTradesProfit, consecutiveLosses, MaxConsecutiveLosses));
                }
                else if (sessionTradesProfit > 0)
                {
                    consecutiveLosses = 0;
                    PrintAndBuffer(string.Format("{0} - [PAS | STRIKES REINICIADOS] Operación global cerrada con ganancia neta ({1:C2}). Contador de strikes en 0.",
                        Time[0], sessionTradesProfit));
                }

                if (consecutiveLosses >= MaxConsecutiveLosses)
                {
                    isDailyLocked = true;
                    dailyLockReason = string.Format("{0} STRIKES CONSECUTIVOS", MaxConsecutiveLosses);
                    if (!soundDailyLockPlayed)
                    {
                        soundDailyLockPlayed = true;
                        PlayStrategySound(SoundDailyLock);
                    }
                    PrintAndBuffer(string.Format("****************************************************************************************\n" +
                                       "{0} - [REGLA DE 3 STRIKES] {1} pérdidas consecutivas registradas. PnL Diario: ${2:F2}.\n" +
                                       "Operativa bloqueada por el resto de la sesión para proteger capital.\n" +
                                       "****************************************************************************************",
                        Time[0], MaxConsecutiveLosses, dailyRealizedPnL));
                }

                // Exportación asíncrona de solo lectura antes de que OnPositionUpdate limpie el estado de la campaña
                ExportPendingCascadaCampaignForJournal();
            }
        }

        private int GetTodayClosedTradesCount()
        {
            int count = 0;
            if (SystemPerformance != null && SystemPerformance.AllTrades != null && SystemPerformance.AllTrades.Count > 0)
            {
                for (int i = 0; i < SystemPerformance.AllTrades.Count; i++)
                {
                    Trade t = SystemPerformance.AllTrades[i];
                    if (t.Exit != null && t.Exit.Time.Date == Time[0].Date)
                        count++;
                }
            }
            return count;
        }

        private void UpdateDailyPnLAndFloors()
        {
            if (!UseDailyManagement) return;

            // 1. Sincronización continua de PnL Realizado de la sesión actual directamente de la colección oficial
            double sessionClosedPnL = 0.0;
            int todayTradesCount = 0;
            if (SystemPerformance != null && SystemPerformance.AllTrades != null && SystemPerformance.AllTrades.Count > 0)
            {
                for (int i = 0; i < SystemPerformance.AllTrades.Count; i++)
                {
                    Trade t = SystemPerformance.AllTrades[i];
                    if (t.Exit != null && t.Exit.Time.Date == Time[0].Date)
                    {
                        sessionClosedPnL += t.ProfitCurrency;
                        todayTradesCount++;
                    }
                }
                dailyRealizedPnL = sessionClosedPnL;
            }

            // =========================================================================
            // INJERTO 3: CANDADO DE VICTORIA TEMPRANA (EXCLUSIVO TRADE 1) - v8.2
            // Si el Trade 1 superó la meta ($450 ES / $45 MES) Y la posición está 100% FLAT: ¡PUM, ADIÓS! A esquiar ⛷️
            // =========================================================================
            if (UseEarlyWinT1 && !isDailyLocked && todayTradesCount >= 1 && Position.MarketPosition == MarketPosition.Flat)
            {
                double effectiveEarlyWinGoal = EarlyWinT1GoalDollars;
                if (dailyRealizedPnL >= effectiveEarlyWinGoal)
                {
                    isDailyLocked = true;
                    dailyLockReason = string.Format("VICTORIA TEMPRANA TRADE 1 (+${0:F2}) - NOS FUIMOS A ESQUIAR ⛷️", dailyRealizedPnL);
                    if (!soundEarlyWinPlayed)
                    {
                        soundEarlyWinPlayed = true;
                        PlayStrategySound(SoundEarlyWin);
                    }
                    Print(string.Format("{0} - [CASCADA_VEGA v10.0 | ¡VICTORIA TEMPRANA TRADE 1!] Trade 1 alcanzó ${1:F2} USD (>= ${2:F2} meta) y posición 100% cerrada. ¡Nos fuimos a esquiar! ⛷️ Operativa bloqueada con la plata a salvo.",
                        Time[0], dailyRealizedPnL, effectiveEarlyWinGoal));
                    return;
                }
            }

            // 2. Trailing y Escalones de Piso Protegido (Ratcheting Up: solo sube, NUNCA baja)
            if (!isDailyLocked)
            {
                // Escalón 3 / Modo Dulce: >= $900 USD ($90 MES) -> ¡Sigue operando y sube el piso con Trailing!
                if (dailyRealizedPnL >= DailyGoal_Piso3)
                {
                    currentDailyTier = 3;
                    peakDailyClosedPnL = Math.Max(peakDailyClosedPnL, dailyRealizedPnL);
                    // REGLA DE ORO DE MODO DULCE (v11.2): El piso NUNCA baja de DailyGoal_Piso3 ($900 ES / $90 MES)
                    double dynamicFloor = Math.Max(DailyGoal_Piso3, peakDailyClosedPnL - DailyTrailingGiveback);
                    if (dynamicFloor > currentDailyFloor)
                    {
                        currentDailyFloor = dynamicFloor;
                        Print(string.Format("{0} - [ESCUDO DIARIO | MODO DULCE BLINDADO] PnL Diario: ${1:F2} USD | Piso dulce blindado en +${2:F2} USD.",
                            Time[0], dailyRealizedPnL, currentDailyFloor));
                    }
                }
                // Escalón 2: >= $600 USD ($60 MES) -> Piso Protegido de +$500 USD (+ $50 MES)
                else if (dailyRealizedPnL >= DailyGoal_Piso2)
                {
                    if (currentDailyFloor < DailyFloor_Piso2)
                    {
                        currentDailyTier = 2;
                        currentDailyFloor = DailyFloor_Piso2;
                        Print(string.Format("{0} - [ESCUDO DIARIO | SEGUNDO ESCALÓN] PnL Diario: ${1:F2} USD | Piso asegurado: +${2:F2} USD.",
                            Time[0], dailyRealizedPnL, currentDailyFloor));
                    }
                }
                // Escalón 1: >= $400 USD ($40 MES) -> Piso Protegido de +$250 USD (+ $25 MES)
                else if (dailyRealizedPnL >= DailyGoal_Piso1)
                {
                    if (currentDailyFloor < DailyFloor_Piso1)
                    {
                        currentDailyTier = 1;
                        currentDailyFloor = DailyFloor_Piso1;
                        Print(string.Format("{0} - [ESCUDO DIARIO | PRIMER ESCALÓN] PnL Diario: ${1:F2} USD | Piso asegurado: +${2:F2} USD.",
                            Time[0], dailyRealizedPnL, currentDailyFloor));
                    }
                }
                // Si el PnL cerrado cayó por debajo del piso protegido ya establecido O del cortacircuito
                else if (dailyRealizedPnL <= -DailyLossLimit || (currentDailyFloor > -DailyLossLimit && dailyRealizedPnL <= currentDailyFloor))
                {
                    isDailyLocked = true;
                    dailyLockReason = string.Format("PISO DE PROTECCIÓN (${0:F2}) ALCANZADO", currentDailyFloor);
                    if (!soundDailyLockPlayed)
                    {
                        soundDailyLockPlayed = true;
                        PlayStrategySound(SoundDailyLock);
                    }
                    Print(string.Format("{0} - [ESCUDO DIARIO | CIERRE POR PISO] PnL Diario Realizado cayó a ${1:F2} (Piso protegido: ${2:F2}). Operativa bloqueada por el resto del día.",
                        Time[0], dailyRealizedPnL, currentDailyFloor));
                }
            }
        }
        #endregion

        #region Interfaz de Control WPF (Botón de Pánico y Atajo Ctrl + Espacio)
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
                Content = isStrategyActive ? string.Format("CascadaVega ACTIVA (v{0})", STRATEGY_VERSION) : string.Format("CascadaVega PAUSADA (v{0})", STRATEGY_VERSION),
                Height = 30,
                Width = 240,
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
                panicButton.Content = isStrategyActive ? string.Format("CascadaVega ACTIVA (v{0})", STRATEGY_VERSION) : string.Format("CascadaVega PAUSADA (v{0})", STRATEGY_VERSION);
                panicButton.Background = isStrategyActive ? Brushes.DarkGreen : Brushes.Crimson;
            }

            if (!isStrategyActive)
            {
                TriggerCustomEvent(o =>
                {
                    if (Position.MarketPosition != MarketPosition.Flat)
                    {
                        LiquidateAllMarket("Boton_Panico_WPF");
                        Print(Time[0] + " - [BOTÓN DE PÁNICO] ¡ORDEN DE PÁNICO EJECUTADA! Posiciones liquidadas a mercado.");
                    }
                    ResetAllTradeCounters();
                }, null);
            }
            else
            {
                Print(Time[0] + " - [CONTROL MANUAL] Estrategia reanudada por el usuario.");
            }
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
        [Display(Name = "1. Confirmación Velas Ratchet (V4/V5)", Description = "v10.0 oficial = 4 (WaitBar5_V4V5: espera Barra 5 con V4+V5). 0 = Off | 1 = Últimas 2 (V3+V4) | 2 = Últimas 3 (V2+V3+V4) | 3 = Todas 4 (V1..V4) | 4 = Barra 5 (V4+V5).", GroupName = LAB_GROUP_NAME, Order = 1)]
        public RatchetCandleConfirmModeEnum RatchetCandleConfirmMode { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "2. Permitir Zona Media (Hasta Banda 1.75)", Description = "v10.0 oficial = true (permite entrar entre Línea Blanca y Banda Azul 1.75 con pista libre). false = exige cerrar antes de Línea Blanca.", GroupName = LAB_GROUP_NAME, Order = 2)]
        public bool RatchetAllowMiddleZone { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 90.0)]
        [Display(Name = "3. Máx Persecución Override % (0 = Base)", Description = "v10.0 oficial = 65%. 0 = usa 47.5% base. >0 permite entrar más lejos del Swing cuando se habilita Zona Media o Barra 5.", GroupName = LAB_GROUP_NAME, Order = 3)]
        public double RatchetMaxSeparationOverridePct { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 20.0)]
        [Display(Name = "4. Bloquear Pegado Antes Midline (Ticks)", Description = "0 = apagado. >0 (ej. 4tk) rechaza entradas que cierran justo pegadas antes de chocar con Línea Blanca (#midline-cerca).", GroupName = LAB_GROUP_NAME, Order = 4)]
        public double RatchetMinPreMidlineTicks { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 60.0)]
        [Display(Name = "5. Pista Mínima Libre a Banda 3.5 (Ticks)", Description = "0 = apagado. >0 (ej. 24tk) exige espacio libre mínimo hasta Upper/Lower 3.5 para cobrar C1 y C2.", GroupName = LAB_GROUP_NAME, Order = 5)]
        public double RatchetMinRoomToBand35Ticks { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "6. SL en Midline si Entra en Zona Media", Description = "v10.0 oficial = false (SL estructural en el Swing). true = si cerró pasando Línea Blanca (Zona Media), ancla el SL en Midline ± 3 ticks.", GroupName = LAB_GROUP_NAME, Order = 6)]
        public bool RatchetUseMidlineSlInMiddleZone { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "7. C1 TP en Banda Azul 1.75 (v10.0)", Description = "v10.0 oficial = true (el Cajero C1 busca toque dinámico de Banda Azul 1.75 opuesta). false = +18 ticks fijo.", GroupName = LAB_GROUP_NAME, Order = 7)]
        public bool RatchetC1TpAtBand175 { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "8. Proteger Ambos en BE al tocar +18tk", Description = "Solo aplica si C1 busca Banda Azul 1.75: al tocar +18 ticks de MFE sube el SL de ambos contratos a Break-Even.", GroupName = LAB_GROUP_NAME, Order = 8)]
        public bool RatchetC1MfeBeEnabled { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "10. Modo 3 Ctos Moderno (1.75+3.5+Choke)", Description = "v10.1 oficial = true: 3 contratos abre _C1/_C2/_C3 independientes (C1 Banda 1.75 + BE Global + C2 Banda 3.5 + C3 Choke, sin Tranca). false = modo legado.", GroupName = LAB_GROUP_NAME, Order = 10)]
        public bool RatchetModern3ContractsMode { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Versión", GroupName = "01. Información", Order = 1)]
        [ReadOnly(true)]
        public string Version
        {
            get { return string.Format("{0} (MES / ES) - Cascada Vega", STRATEGY_VERSION); }
            set { }
        }

        [NinjaScriptProperty]
        [Display(Name = "Pestaña Output NT8", Description = "OutputTab1 = Output 1 (por defecto) | OutputTab2 = Output 2 (separa logs por estrategia).", GroupName = "01. Información", Order = 2)]
        public PrintTo OutputTab { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10)]
        [Display(Name = "Número de Contratos", Description = "Selector v10.1 (3 por defecto): 1 = Cajero Solitario | 2 = Cajero + Banda 3.5 | 3 = Escuadrón Moderno (C1 1.75 + C2 3.5 + C3 Choke)", GroupName = "02. Gestión de Posición", Order = 1)]
        public int Contracts { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Hora Inicio RTH (HHMMSS)", Description = "09:35 AM = 93500 (Inicia en pausa para activación manual con Ctrl + Espacio)", GroupName = "03. Horario Operativo", Order = 1)]
        public int StartTime { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Hora Fin Entradas (HHMMSS)", Description = "03:45 PM = 154500 (Bloquea la apertura de nuevos trades al acercarse el cierre)", GroupName = "03. Horario Operativo", Order = 2)]
        public int StopEntriesTime { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Hora Cierre Forzoso (HHMMSS)", Description = "04:00 PM = 160000 (Liquidación forzosa a mercado al terminar la sesión RTH)", GroupName = "03. Horario Operativo", Order = 3)]
        public int ForceCloseTime { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Activar Gestión Diaria", Description = "Activa el Escudo de Cuenta con Cortacircuito, Escalones de Protección y Trailing Infinito", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 1)]
        public bool UseDailyManagement { get; set; }

        [NinjaScriptProperty]
        [Range(5.0, 5000.0)]
        [Display(Name = "Cortacircuito Diario Inicial ($)", Description = "Pérdida máxima acumulada en el día para apagar inmediatamente la operativa (-$650 ES = 2.5 a 3 vidas / -$65 MES)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 2)]
        public double DailyLossLimit { get; set; }

        [NinjaScriptProperty]
        [Range(5.0, 5000.0)]
        [Display(Name = "Meta Escalón 1 ($)", Description = "Ganancia diaria para clavar el Primer Piso (+ $400 ES / +$40 MES)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 3)]
        public double DailyGoal_Piso1 { get; set; }

        [NinjaScriptProperty]
        [Range(5.0, 5000.0)]
        [Display(Name = "Piso Protegido Escalón 1 ($)", Description = "Ganancia mínima garantizada al tocar el Escalón 1 (+ $250 ES / +$25 MES)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 4)]
        public double DailyFloor_Piso1 { get; set; }

        [NinjaScriptProperty]
        [Range(10.0, 10000.0)]
        [Display(Name = "Meta Escalón 2 ($)", Description = "Ganancia diaria para clavar el Segundo Piso (+ $600 ES / +$60 MES)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 5)]
        public double DailyGoal_Piso2 { get; set; }

        [NinjaScriptProperty]
        [Range(5.0, 10000.0)]
        [Display(Name = "Piso Protegido Escalón 2 ($)", Description = "Ganancia mínima garantizada al tocar el Escalón 2 (+ $500 ES / +$50 MES)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 6)]
        public double DailyFloor_Piso2 { get; set; }

        [NinjaScriptProperty]
        [Range(10.0, 20000.0)]
        [Display(Name = "Umbral Modo Dulce ($)", Description = "Ganancia diaria para activar el Trailing Diario Infinito (+ $900 ES / +$90 MES)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 7)]
        public double DailyGoal_Piso3 { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 2000.0)]
        [Display(Name = "Colchón Trailing Infinito ($)", Description = "Retroceso máximo permitido desde el récord diario alcanzado ($150 ES / $15 MES)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 8)]
        public double DailyTrailingGiveback { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10)]
        [Display(Name = "Máximo Strikes Seguidos", Description = "Número de pérdidas consecutivas para apagar el bot por el resto del día (3 por defecto)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 9)]
        public int MaxConsecutiveLosses { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Activar Corte de Mediodía", Description = "A las 12:00 PM EST apaga estrictamente nuevas entradas para proteger las ganancias del día", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 10)]
        public bool UseTier1LunchCutoff { get; set; }

        [NinjaScriptProperty]
        [Range(100000, 160000)]
        [Display(Name = "Hora Límite Mediodía (HHmmss)", Description = "Hora de corte para el receso de mediodía (120000 = 12:00 PM EST)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 11)]
        public int Tier1CutoffTime { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Activar Tranca Universal de Escalón", Description = "Al alcanzar la meta de cualquier escalón ($400, $600 o $900), asegura ese piso con una tranca indestructible y busca bonus", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 12)]
        public bool UseTrancaUniversal { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Tranca Solo Desde Escalón 2 ($600+)", Description = "Deja correr libre el trade en piso inicial y solo tranca al tocar Escalón 2 ($600) o Modo Dulce ($900)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 13)]
        public bool TrancaOnlyFromTier2 { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 500.0)]
        [Display(Name = "Tranca Dólares de Sprint Bonus ($)", Description = "Ganancia adicional en USD a buscar tras clavar la tranca del escalón ($100 ES / $10 MES)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 14)]
        public double TrancaBonusDollars { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 50.0)]
        [Display(Name = "Tranca Colchón de Comisiones ($)", Description = "Margen de seguridad sobre el piso para garantizar que quede limpio tras comisiones ($10 ES / $1 MES)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 15)]
        public double TrancaSafetyDollars { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 500.0)]
        [Display(Name = "Tranca Distancia Mínima Filtro Anti-Asfixia ($)", Description = "Distancia mínima en USD para armar la Tranca. Si falta menos de esto para el escalón, se apaga para no asfixiar el trade ($125 ES / $12.5 MES)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 16)]
        public double MinTrancaDistanceDollars { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 200.0)]
        [Display(Name = "Tranca Colchón Conquista Adamantium ($)", Description = "Penetración requerida por encima del escalón para clavar la Tranca ($50 ES / $5 MES = 4 ticks)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 17)]
        public double TrancaConquestBufferDollars { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 100.0)]
        [Display(Name = "Tranca Anclaje de Titanio sobre Escalón ($)", Description = "Margen de anclaje por encima de cada escalón para sellar la entrada ($20 ES / $2 MES)", GroupName = "04. Escudo de Cuenta (3 Pisos)", Order = 18)]
        public double TrancaAnchorDollars { get; set; }

        // === PARÁMETROS RETIRADOS EN v12.1 (SOBB Y Z1 OCULTOS DE LA UI) ===
        [Browsable(false)]
        [XmlIgnore]
        public int SobbRequiredFloatingBars { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public int SobbMaxFloatingBarsWindow { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public int SobbTp1Ticks { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public int SobbTp2Ticks { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public int SobbMaxSlTicks { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public int SobbChokeThresholdTicks { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public int SobbChokeTicks { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public double SobbSlopeThreshold { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public int MinBarsZona1 { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public int Z1MaxBarsToMidline { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public int Z1MaxZone0Ticks { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public int Zone1Tp1Ticks { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public int Zone1Tp2Ticks { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public int Zone1ChokeTicks { get; set; }

        [Browsable(false)]
        [XmlIgnore]
        public double Zona1SlopeThreshold { get; set; }

        // === ASES ACTIVOS EN v8.1 ===
        [NinjaScriptProperty]
        [Display(Name = "0a. Activar Cascada Surfer", Description = "Activa o desactiva el As 4 Cascada Surfer (Disparos en tendencia por aceleración LinReg/ATR)", GroupName = "05. As 4: Cascada Surfer", Order = 0)]
        public bool CascadaEnabled { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "0b. Cascada Modo Operativo", Description = "SoloApertura (Francotirador de Apertura 10:00-10:10 AM) o TodoElDia (Cascada libre toda la sesión)", GroupName = "05. As 4: Cascada Surfer", Order = 1)]
        public CascadaModoEnum CascadaModoOperativo { get; set; }

        [NinjaScriptProperty]
        [Range(1, 60)]
        [Display(Name = "0c. Cascada Ventana Apertura (Minutos)", Description = "Minutos desde CascadaStartTime en los que Cascada puede operar en modo SoloApertura (10 min por defecto: 10:00 a 10:10 AM)", GroupName = "05. As 4: Cascada Surfer", Order = 2)]
        public int CascadaVentanaMinutos { get; set; }

        [NinjaScriptProperty]
        [Range(1, 5)]
        [Display(Name = "0d. Cascada Max Trades Apertura", Description = "Número máximo de disparos permitidos para Cascada en la ventana de apertura (1 por defecto)", GroupName = "05. As 4: Cascada Surfer", Order = 3)]
        public int CascadaMaxTradesApertura { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Cascada Hora Inicio (HHMMSS)", Description = "Hora mínima para disparar Cascada (10:00 AM = 100000 para evitar trampas de pre-mercado)", GroupName = "05. As 4: Cascada Surfer", Order = 4)]
        public int CascadaStartTime { get; set; }

        [NinjaScriptProperty]
        [Range(1, 3)]
        [Display(Name = "Cascada Contratos Modo Exploratorio", Description = "Contratos a operar en Cascada (1 contrato para modo exploratorio ágil)", GroupName = "05. As 4: Cascada Surfer", Order = 5)]
        public int CascadaFirstEntryContracts { get; set; }

        [NinjaScriptProperty]
        [Range(5, 200)]
        [Display(Name = "Cascada Barras Mínimas", Description = "Barras mínimas con EMA 200 separada de Banda 3.5 para confirmar tendencia de fondo (25 por defecto)", GroupName = "05. As 4: Cascada Surfer", Order = 6)]
        public int CascadaMinBars { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10)]
        [Display(Name = "Barras Confirmacion Pendiente", Description = "Número de barras consecutivas requeridas con aceleración >= Umbral antes de disparar (2 por defecto)", GroupName = "05. As 4: Cascada Surfer", Order = 7)]
        public int CascadaSlopeConfirmBars { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10)]
        [Display(Name = "Barras Lookback LinReg TEMA 9", Description = "Barras de atraso para calcular la pendiente de regresión lineal sobre la TEMA 9 (3 por defecto)", GroupName = "05. As 4: Cascada Surfer", Order = 8)]
        public int CascadaTemaLinRegBars { get; set; }

        [NinjaScriptProperty]
        [Range(1, 50)]
        [Display(Name = "Barras Enfriamiento 2do Disparo", Description = "Barras de espera tras salir del primer disparo antes de permitir el 2do boleto quirúrgico (10 por defecto)", GroupName = "05. As 4: Cascada Surfer", Order = 9)]
        public int CascadaSecondTicketCooldownBars { get; set; }

        [NinjaScriptProperty]
        [Range(5.0, 500.0)]
        [Display(Name = "Cascada Candado Trigger (USD)", Description = "Umbral de ganancia flotante en USD para activar el Candado dinámico a favor ($250 ES = 20 ticks / $25 MES)", GroupName = "05. As 4: Cascada Surfer", Order = 10)]
        public double CascadaLockTriggerDollars { get; set; }

        [NinjaScriptProperty]
        [Range(6, 40)]
        [Display(Name = "Cascada SL Máximo de Seguridad (Ticks)", Description = "Tope máximo de pérdida estructural inicial para Cascada (24 ticks = 6 pts = $300 ES / $30 MES)", GroupName = "05. As 4: Cascada Surfer", Order = 11)]
        public int CascadaMaxSlTicks { get; set; }

        [NinjaScriptProperty]
        [Range(5.0, 3000.0)]
        [Display(Name = "Cascada Umbral Súper Win (USD)", Description = "Ganancia mínima neta en USD en un trade para activar la Cuarentena de Saciedad ($180 ES / $18 MES)", GroupName = "05. As 4: Cascada Surfer", Order = 12)]
        public double CascadaBigWinThresholdDollars { get; set; }

        [NinjaScriptProperty]
        [Range(10, 240)]
        [Display(Name = "Cascada Cuarentena (Minutos)", Description = "Minutos de congelamiento de Cascada tras una victoria ($180+) para evitar sobreoperar (10 min oficial)", GroupName = "05. As 4: Cascada Surfer", Order = 13)]
        public int CascadaQuarantineMinutes { get; set; }

        [NinjaScriptProperty]
        [Range(0.05, 1.0)]
        [Display(Name = "Cascada Umbral Pendiente Base", Description = "Umbral base de aceleración de Pendiente Normalizada (LinReg 5 / ATR 14) para arranque (0.16 por defecto v10.0)", GroupName = "05. As 4: Cascada Surfer", Order = 14)]
        public double CascadaSlopeThreshold { get; set; }

        [NinjaScriptProperty]
        [Range(0.10, 0.50)]
        [Display(Name = "Cascada Umbral Gatillo Barra 2", Description = "Umbral de aceleración exigido en la barra 2 de confirmación para gatillar (0.17 institucional v10.0)", GroupName = "05. As 4: Cascada Surfer", Order = 15)]
        public double CascadaSlopeTriggerThreshold { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Cascada Filtro Macro Estricto (Cruce Medias)", Description = "Si está activo, exige que la EMA 200 cruce la Línea Media. Si está inactivo, solo exige precio del lado correcto de ambas.", GroupName = "05. As 4: Cascada Surfer", Order = 16)]
        public bool CascadaFiltroMacroEstricto { get; set; }

        [NinjaScriptProperty]
        [Range(2, 30)]
        [Display(Name = "Cascada Umbral Sobreextensión Exterior (Ticks)", Description = "Margen de ticks fuera de Banda 3.5 donde se activa el SL de Oxígeno en Sobreextensión (8 ticks por defecto)", GroupName = "05. As 4: Cascada Surfer", Order = 17)]
        public int CascadaOutsideThresholdTicks { get; set; }

        [NinjaScriptProperty]
        [Range(10, 100)]
        [Display(Name = "Cascada Techo Máximo Exterior (Ticks)", Description = "Límite máximo de ticks fuera de Banda 3.5 para permitir disparo (27 ticks por defecto v10.0)", GroupName = "05. As 4: Cascada Surfer", Order = 18)]
        public int CascadaMaxOutsideTicks { get; set; }

        [NinjaScriptProperty]
        [Range(4, 30)]
        [Display(Name = "Cascada SL Sobreextensión (Ticks)", Description = "Distancia de Stop Loss en ticks cuando Cascada entra en sobreextensión exterior (12 ticks = 3 pts / -$150 ES)", GroupName = "05. As 4: Cascada Surfer", Order = 19)]
        public int CascadaOutsideSlTicks { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Cascada Salida Solo por Cierre (Close[0])", Description = "Si está activo, la salida en Banda 1.75 exige que la vela CIERRE al otro lado, ignorando mechas intra-vela.", GroupName = "05. As 4: Cascada Surfer", Order = 20)]
        public bool CascadaExitOnCloseOnly { get; set; }

        [NinjaScriptProperty]
        [Range(0, 10)]
        [Display(Name = "Cascada Respiro Banda 1.75 (Ticks)", Description = "Respiro de penetración en ticks más allá de la Banda 1.75 antes de ejecutar el trailing stop (0 ticks por defecto)", GroupName = "05. As 4: Cascada Surfer", Order = 21)]
        public int CascadaBandOffsetTicks { get; set; }

        [NinjaScriptProperty]
        [Range(4, 30)]
        [Display(Name = "Cascada C1 TP (Ticks)", Description = "(Compatibilidad NT8)", GroupName = "05. As 4: Cascada Surfer", Order = 22)]
        public int CascadaTp1Ticks { get; set; }

        [NinjaScriptProperty]
        [Range(8, 50)]
        [Display(Name = "Cascada C2 TP (Ticks)", Description = "(Compatibilidad NT8)", GroupName = "05. As 4: Cascada Surfer", Order = 23)]
        public int CascadaTp2Ticks { get; set; }

        [NinjaScriptProperty]
        [Range(2, 20)]
        [Display(Name = "Cascada C3 Ahogo (Ticks)", Description = "(Compatibilidad NT8)", GroupName = "05. As 4: Cascada Surfer", Order = 24)]
        public int CascadaChokeTicks { get; set; }

        [NinjaScriptProperty]
        [Range(4, 30)]
        [Display(Name = "Cascada Anti-Hook Distancia Mín (Ticks)", Description = "Mínimo de ticks de pista libre frente a un Swing High/Low en zona extrema para autorizar disparo (10 ticks)", GroupName = "05. As 4: Cascada Surfer", Order = 25)]
        public int CascadaAntiHookMinDistanceTicks { get; set; }

        #region Propiedades As 3: Ratchet v10.0 (Swing Surfer de Expansión Porcentual Multicontrato)
        [NinjaScriptProperty]
        [Display(Name = "1. Activar Ratchet v10.0", Description = "Activa el As 3 Ratchet v10.0 Bidireccional con Arquitectura Porcentual Dinámica y liquidación de C2 en Banda 3.5", GroupName = RATCHET_GROUP_NAME, Order = 1)]
        public bool RatchetEnabled { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "1b. Activar Ratchet Cortos", Description = "Habilita la búsqueda y ejecución de operaciones en Corto (Shorts) para Ratchet", GroupName = RATCHET_GROUP_NAME, Order = 2)]
        public bool RatchetShortsEnabled { get; set; }

        [NinjaScriptProperty]
        [Range(2, 20)]
        [Display(Name = "2. Fuerza del Swing (Strength)", Description = "Barras a izquierda y derecha requeridas para confirmar el pivote estructural (4 barras por defecto)", GroupName = RATCHET_GROUP_NAME, Order = 3)]
        public int RatchetSwingStrength { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10)]
        [Display(Name = "3. Offset SL bajo/sobre Swing (Ticks)", Description = "Ticks de respiro más allá del Swing Low/High para fijar el Stop Loss inicial (2 ticks por defecto)", GroupName = RATCHET_GROUP_NAME, Order = 4)]
        public int RatchetSlOffsetTicks { get; set; }

        [NinjaScriptProperty]
        [Range(6, 40)]
        [Display(Name = "4. SL Máximo de Seguridad (Ticks)", Description = "Tope máximo de pérdida estructural inicial para Ratchet (24 ticks = 6 pts = $300 ES / $30 MES)", GroupName = RATCHET_GROUP_NAME, Order = 5)]
        public int RatchetMaxSlTicks { get; set; }

        [NinjaScriptProperty]
        [Range(2, 50)]
        [Display(Name = "5. Choke Ticks fuera de Banda 3.5", Description = "Ticks por fuera de Banda Grande 3.5 requeridos para activar Fase 4 Choke Parabólico (12 ticks por defecto v10.0)", GroupName = RATCHET_GROUP_NAME, Order = 6)]
        public int RatchetChokeOutsideTicks { get; set; }

        [NinjaScriptProperty]
        [Range(2, 20)]
        [Display(Name = "6. Trailing Choke Parabólico (Ticks)", Description = "Ticks ceñidos detrás del extremo alcanzado una vez en Fase 4 Choke (4 ticks por defecto)", GroupName = RATCHET_GROUP_NAME, Order = 7)]
        public int RatchetChicleTicks { get; set; }

        [NinjaScriptProperty]
        [Range(-10, 20)]
        [Display(Name = "7. Offset C2 Banda 3.5 (Ticks)", Description = "Ticks de ajuste sobre Banda 3.5 para liquidar Contrato 2 o Monocontrato (0 ticks = cobro en el toque exacto de Banda 3.5 v10.0)", GroupName = RATCHET_GROUP_NAME, Order = 8)]
        public int RatchetC2UpperBigOffsetTicks { get; set; }

        [NinjaScriptProperty]
        [Range(2, 30)]
        [Display(Name = "8. Separación Mínima Base/Techo Swing (Ticks)", Description = "Separación mínima en ticks entre la base/techo de la vela 4 y el Swing para confirmar despegue real (6 ticks = 1.5 pts v10.0)", GroupName = RATCHET_GROUP_NAME, Order = 9)]
        public int RatchetMinLowSeparationTicks { get; set; }

        [NinjaScriptProperty]
        [Range(10.0, 90.0)]
        [Display(Name = "9. Filtro Anti-Persecución: Consumo Máximo Canal (%)", Description = "Porcentaje máximo del ancho total del canal que el precio puede haber recorrido desde el Swing (47.5% base / 65% override Zona Media en v10.0). Evita compras en techos o ventas en suelos.", GroupName = RATCHET_GROUP_NAME, Order = 10)]
        public double RatchetMaxSeparationPercent { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "10. Activar Chequeo de Salud (Health-Check)", Description = "Evalúa si el trade arrancó con fuerza tras N barras; si está estancado y la pendiente de Línea Media está en contra, aborta a Breakeven salvando de stops llenos (activo por defecto v10.0)", GroupName = RATCHET_GROUP_NAME, Order = 11)]
        public bool RatchetHealthCheckEnabled { get; set; }

        [NinjaScriptProperty]
        [Range(5, 30)]
        [Display(Name = "11. Barras Chequeo de Salud", Description = "Número de barras transcurridas en la posición para evaluar el Chequeo de Salud (10 barras por defecto)", GroupName = RATCHET_GROUP_NAME, Order = 12)]
        public int RatchetHealthCheckBars { get; set; }

        [NinjaScriptProperty]
        [Range(0, 16)]
        [Display(Name = "12. Ganancia Máxima Estancamiento (Ticks)", Description = "Ganancia máxima en ticks para considerar el trade estancado si la pendiente está en contra (4 ticks = 1 pt por defecto)", GroupName = RATCHET_GROUP_NAME, Order = 13)]
        public int RatchetHealthCheckMaxPnlTicks { get; set; }

        [NinjaScriptProperty]
        [Range(5, 100)]
        [Display(Name = "13. Barras de Enfriamiento tras Pérdida", Description = "Barras de congelamiento obligatorio tras un Stop Loss o aborto prematuro para Ratchet (40 barras por defecto)", GroupName = RATCHET_GROUP_NAME, Order = 14)]
        public int RatchetLossCooldownBars { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "14. Activar Aborto por Swing Prematuro", Description = "Si tras N barras de entrar el precio no superó el último Swing o techo relevante, aborta inmediatamente (v10.0)", GroupName = RATCHET_GROUP_NAME, Order = 15)]
        public bool RatchetEarlySwingAbortEnabled { get; set; }

        [NinjaScriptProperty]
        [Range(4, 30)]
        [Display(Name = "15. Ventana Máxima Barras Aborto Swing", Description = "Barras de respiro tras la entrada antes de evaluar si el precio rompió el techo/suelo prematuro (10 barras por defecto v10.0)", GroupName = RATCHET_GROUP_NAME, Order = 16)]
        public int RatchetEarlySwingMaxBars { get; set; }

        [NinjaScriptProperty]
        [Range(0, 10)]
        [Display(Name = "16. Tolerancia Confirmación Swing (Ticks)", Description = "Ticks de margen respecto al swing para considerar superado el nivel (0 ticks por defecto v10.0)", GroupName = RATCHET_GROUP_NAME, Order = 17)]
        public int RatchetEarlySwingConfirmTicks { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "9. Activar Aborto en Cuna (Anti-Muerte Súbita)", Description = "v10.0 oficial = false (deja respirar el retest del Swing). true = detecta en 2 a 4 barras si hay 2 velas consecutivas en contra y TEMA9 doblada.", GroupName = LAB_GROUP_NAME, Order = 9)]
        public bool RatchetAbortoCunaEnabled { get; set; }

        [NinjaScriptProperty]
        [Range(2, 6)]
        [Display(Name = "16c. Ventana Máxima Barras en Cuna", Description = "Ventana máxima de barras tras la entrada para evaluar el aborto en cuna (2 a 4 barras por defecto v10.0)", GroupName = RATCHET_GROUP_NAME, Order = 19)]
        public int RatchetCunaMaxBars { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 100.0)]
        [Display(Name = "17. Profundidad Mínima Swing Zona 1 (%)", Description = "Filtro A: Porcentaje mínimo de penetración en Zona 1 (entre Banda 1.75 y Banda 3.5) que debe tener el Swing Low/High (15% por defecto v10.0). Asegura descuento institucional real.", GroupName = RATCHET_GROUP_NAME, Order = 20)]
        public double RatchetMinSwingDepthPercent { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 50.0)]
        [Display(Name = "18. Separación Mínima EMA200 a Banda 1.75 (%)", Description = "Filtro B1: Separación mínima de la EMA 200 por fuera del canal pequeño 1.75 expresada como porcentaje del canal total (5% por defecto v10.0). Evita operar en compresión o choppiness.", GroupName = RATCHET_GROUP_NAME, Order = 21)]
        public double RatchetEmaMinSeparationPercent { get; set; }

        [NinjaScriptProperty]
        [Range(-1.0, 1.0)]
        [Display(Name = "19. Umbral Mínimo Pendiente EMA200", Description = "Filtro B2: Umbral mínimo de pendiente normalizada de la EMA 200 (>= +0.01 para Largos, <= -0.01 para Cortos por defecto v10.0).", GroupName = RATCHET_GROUP_NAME, Order = 22)]
        public double RatchetEmaMinSlopeThreshold { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 2.0)]
        [Display(Name = "20. Pendiente Mínima Inercia TEMA 9 (pts/barra)", Description = "Filtro Inercia TEMA 9: Inclinación mínima en puntos por barra de la media rápida desde el Swing Low/High (+0.67 en Long / -0.67 en Short por defecto v10.0). Descarta rebotes planos sin fuerza.", GroupName = RATCHET_GROUP_NAME, Order = 23)]
        public double RatchetMinTemaSlope { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "21. Peldaño Estricto Vela 4 (Ambos Extremos)", Description = "Si es True, exige peldaño estricto con ambos extremos. Si es False (por defecto v10.0), solo exige quiebre direccional (High >= High[1] en Largos, Low <= Low[1] en Cortos) permitiendo mechas contrarias.", GroupName = RATCHET_GROUP_NAME, Order = 24)]
        public bool RatchetStrictPeldanoEnabled { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "22. Exigir Entrada Antes de Línea Media (Solo Descuento)", Description = "Si es True (por defecto), prohíbe compras por encima de la Línea Media y ventas por debajo de ella (salvo Zona Media activa en v10.0), asegurando operar con descuento institucional.", GroupName = RATCHET_GROUP_NAME, Order = 25)]
        public bool RatchetRequireOriginZoneOnly { get; set; }

        [NinjaScriptProperty]
        [Range(6, 50)]
        [Display(Name = "23. Meta El Cajero 1-2 Contratos (Ticks)", Description = "Objetivo TP Limit fallback para El Cajero cuando se opera con 1 o 2 contratos (18 ticks por defecto v10.0 si Banda Azul 1.75 está apagada). En 1 contrato cierra el 100%; en 2 contratos libera al 2do hacia Banda 3.5.", GroupName = RATCHET_GROUP_NAME, Order = 26)]
        public int RatchetCajeroTargetTicks { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "24. Activar Break-Even Global tras C1", Description = "v10.0: Al cobrar C1 (El Cajero), mueve automáticamente el SL de los contratos restantes (C2/C3) al nivel donde el trade completo no pierde dinero (~$0 o verde), manteniendo colchón de aire.", GroupName = RATCHET_GROUP_NAME, Order = 27)]
        public bool RatchetGlobalBeEnabled { get; set; }

        [NinjaScriptProperty]
        [Range(0, 10)]
        [Display(Name = "25. Reserva Comisiones BE Global (Ticks)", Description = "Ticks reservados de la ganancia de C1 para cubrir comisiones al calcular el Break-Even Global (por defecto: 3 ticks = $3.75 USD MES)", GroupName = RATCHET_GROUP_NAME, Order = 28)]
        public int RatchetBeCommissionBufferTicks { get; set; }

        [NinjaScriptProperty]
        [Range(0, 24)]
        [Display(Name = "26. Colchón Máximo Respiro BE Global (Ticks)", Description = "Máximo de ticks detrás de la entrada permitido al SL en Break-Even Global (por defecto: 10 ticks en modo 2 contratos / escalado automático en 3 contratos)", GroupName = RATCHET_GROUP_NAME, Order = 29)]
        public int RatchetBeMaxCushionTicks { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "27. Orden Stop Loss Real en Broker (v10.0)", Description = "v10.0: Coloca una orden Stop Loss física real en el broker (SetStopLoss) desde la entrada para evitar deslizamientos intra-vela como los cierres OnBarClose.", GroupName = RATCHET_GROUP_NAME, Order = 30)]
        public bool RatchetUseBrokerStopOrder { get; set; }
        #endregion

        #region Propiedades As 5: Extremo a Extremo (PROPUESTA-C7 - 1 Contrato)
        [NinjaScriptProperty]
        [Display(Name = "1. Activar As 5 Extremo a Extremo", Description = "v10.2 (PROPUESTA-C7): Nuevo As monocontrato que caza giros desde afuera de Banda 3.5 hacia el extremo opuesto del canal.", GroupName = EXTREMO_GROUP_NAME, Order = 1)]
        public bool ExtremoEnabled { get; set; }

        [NinjaScriptProperty]
        [Range(2, 15)]
        [Display(Name = "2. Fuerza Swing Exterior", Description = "Barras a izquierda y derecha para confirmar Swing fuera de Banda 3.5 (4 por defecto).", GroupName = EXTREMO_GROUP_NAME, Order = 2)]
        public int ExtremoSwingStrength { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "3. Filtro EMA 200 (Ubicación Macro)", Description = "0 = Contra EMA200 afuera 1.75 (Oficial 12/18) | 1 = Afuera 3.5 | 2 = Solo contra EMA200 | 3 = Cualquier EMA.", GroupName = EXTREMO_GROUP_NAME, Order = 3)]
        public ExtremoEmaFilterModeEnum ExtremoEmaMode { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 100.0)]
        [Display(Name = "4. ADX Máximo Permitido (0 = Off)", Description = "Descarta picos falsos en tendencias hirviendo (ej. 32.0 filtra trampas con ADX 34-38 del 12/18).", GroupName = EXTREMO_GROUP_NAME, Order = 4)]
        public double ExtremoMaxAdx { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "5. Exigir ADX Bajando", Description = "Si es true, exige ADX[0] < ADX[1] para confirmar desaceleración de la tendencia previa.", GroupName = EXTREMO_GROUP_NAME, Order = 5)]
        public bool ExtremoRequireAdxFalling { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 1.0)]
        [Display(Name = "6. Pendiente Máx Canal Enfriada (0 = Off)", Description = "Pendiente normalizada máxima permitida en contra del giro (0.15 evita picos con canal aún hirviendo).", GroupName = EXTREMO_GROUP_NAME, Order = 6)]
        public double ExtremoMaxChannelSlope { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "7. Esperar 5ta Barra (V4+V5)", Description = "false = entra en barra 4 con vela a favor (regla original C7). true = exige confirmación adicional en barra 5.", GroupName = EXTREMO_GROUP_NAME, Order = 7)]
        public bool ExtremoWaitBar5 { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "8. Exigir Cierre Antes de Midline", Description = "Si es true, descarta disparos que en la vela gatillo ya cruzaron la Línea Blanca.", GroupName = EXTREMO_GROUP_NAME, Order = 8)]
        public bool ExtremoRequirePreMidline { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 80.0)]
        [Display(Name = "9. Pista Mínima Libre al Target (Ticks)", Description = "Distancia mínima libre hasta la banda objetivo opuesta (20 ticks por defecto).", GroupName = EXTREMO_GROUP_NAME, Order = 9)]
        public double ExtremoMinRoomToTargetTicks { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10)]
        [Display(Name = "10. Offset SL Swing (Ticks)", Description = "Ticks de respiro detrás del Swing exterior para anclar el Stop Loss inicial (2 ticks por defecto).", GroupName = EXTREMO_GROUP_NAME, Order = 10)]
        public int ExtremoSlOffsetTicks { get; set; }

        [NinjaScriptProperty]
        [Range(0, 60)]
        [Display(Name = "11. SL Máximo de Seguridad (Ticks, 0=Sin Tope)", Description = "Tope máximo de Stop Loss inicial en 1 contrato (28 ticks = -$35 MES por defecto).", GroupName = EXTREMO_GROUP_NAME, Order = 11)]
        public int ExtremoMaxSlTicks { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "12. Mover SL a BE+2tk al tocar Midline", Description = "true = protege el trade en +2 ticks apenas el rebote alcanza la Línea Blanca (Midline).", GroupName = EXTREMO_GROUP_NAME, Order = 12)]
        public bool ExtremoMoveBeAtMidline { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "13. Objetivo Final (Target)", Description = "0 = Banda 3.5 Opuesta (C7 puro) | 1 = Banda 1.75 Opuesta | 2 = Banda 3.5 + Choke 4tk.", GroupName = EXTREMO_GROUP_NAME, Order = 13)]
        public ExtremoTargetModeEnum ExtremoTargetMode { get; set; }

        [NinjaScriptProperty]
        [Range(-20, 20)]
        [Display(Name = "14. Offset en Banda Objetivo (Ticks)", Description = "Ajuste en ticks al cobro de Banda 3.5 opuesta (0 = toque exacto; negativo = cobra unos ticks antes).", GroupName = EXTREMO_GROUP_NAME, Order = 14)]
        public int ExtremoTargetOffsetTicks { get; set; }

        [NinjaScriptProperty]
        [Range(0, 80)]
        [Display(Name = "15. Enfriamiento tras SL (Barras)", Description = "Barras de pausa tras un Stop Loss en As 5 antes de evaluar otro giro (20 por defecto).", GroupName = EXTREMO_GROUP_NAME, Order = 15)]
        public int ExtremoCooldownBars { get; set; }
        #endregion

        [NinjaScriptProperty]
        [Range(5, 50)]
        [Display(Name = "Período TEMA", GroupName = "07. Indicadores Macro", Order = 1)]
        public int TemaPeriod { get; set; }

        [NinjaScriptProperty]
        [Range(20, 500)]
        [Display(Name = "Período EMA 200", GroupName = "07. Indicadores Macro", Order = 2)]
        public int EmaPeriod { get; set; }

        [NinjaScriptProperty]
        [Range(10, 200)]
        [Display(Name = "Período Keltner", GroupName = "07. Indicadores Macro", Order = 3)]
        public int KeltnerPeriod { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 6.0)]
        [Display(Name = "Multiplicador Keltner Grande", GroupName = "07. Indicadores Macro", Order = 4)]
        public double KeltnerBigMult { get; set; }

        [NinjaScriptProperty]
        [Range(0.5, 3.0)]
        [Display(Name = "Multiplicador Keltner Pequeño", GroupName = "07. Indicadores Macro", Order = 5)]
        public double KeltnerSmallMult { get; set; }

        [NinjaScriptProperty]
        [Range(0.5, 10.0)]
        [Display(Name = "Mínimo Cruce TEMA (Ticks)", GroupName = "07. Indicadores Macro", Order = 6)]
        public double MinCrossTicks { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10)]
        [Display(Name = "Offset Stop Loss (Ticks)", GroupName = "07. Indicadores Macro", Order = 7)]
        public int SlOffsetTicks { get; set; }

        [NinjaScriptProperty]
        [Range(2, 20)]
        [Display(Name = "Colchón Mínimo Seguridad SL (Ticks)", GroupName = "07. Indicadores Macro", Order = 8)]
        public int MinSafetySlTicks { get; set; }

        #region Propiedades Injerto 1: Franco-Tirador Trade 1 (TP Fijo v1.0)
        [NinjaScriptProperty]
        [Display(Name = "1. Activar TP Fijo Trade 1", Description = "Activa el Take Profit Fijo de Franco-Tirador exclusivamente para el Trade 1", GroupName = "08. Franco-Tirador Trade 1 (TP Fijo)", Order = 1)]
        public bool UseT1FixedTp { get; set; }

        [NinjaScriptProperty]
        [Range(5.0, 5000.0)]
        [Display(Name = "2. TP Fijo Trade 1 ($)", Description = "Ganancia fija en USD para cerrar Trade 1 en el blanco exacto ($470 ES = 38 ticks / $47 MES)", GroupName = "08. Franco-Tirador Trade 1 (TP Fijo)", Order = 2)]
        public double T1FixedTpDollars { get; set; }
        #endregion

        #region Propiedades Injerto 2: Clímax Ratchet Asfixiante Trades Posteriores (v1.0)
        [NinjaScriptProperty]
        [Display(Name = "1. Activar Clímax Ratchet", Description = "Activa el modo Clímax con Ratchet Asfixiante en trades posteriores (Trade 2+)", GroupName = "09. Clímax Ratchet Asfixiante", Order = 1)]
        public bool UseClimaxRatchet { get; set; }

        [NinjaScriptProperty]
        [Range(5.0, 5000.0)]
        [Display(Name = "2. Clímax: Meta de Ganancia Flash ($)", Description = "Umbral de ganancia en USD para activar Modo Clímax Ratchet ($200 ES / $20 MES)", GroupName = "09. Clímax Ratchet Asfixiante", Order = 2)]
        public double ClimaxTriggerDollars { get; set; }

        [NinjaScriptProperty]
        [Range(1, 20)]
        [Display(Name = "3. Clímax: Respiro de Asfixia Ratchet (Ticks)", Description = "Ticks de trailing ceñido detrás del precio pico una vez en Clímax (3 ticks por defecto = 0.75 pts = $37.50 ES / $3.75 MES)", GroupName = "09. Clímax Ratchet Asfixiante", Order = 3)]
        public int ClimaxRatchetOffsetTicks { get; set; }
        #endregion

        #region Propiedades Injerto 3: Victoria Temprana Trade 1 (v1.0)
        [NinjaScriptProperty]
        [Display(Name = "1. Activar Victoria Temprana T1", Description = "Si el Trade 1 supera la meta, apaga el bot y nos vamos a esquiar ⛷️", GroupName = "10. Victoria Temprana Trade 1", Order = 1)]
        public bool UseEarlyWinT1 { get; set; }

        [NinjaScriptProperty]
        [Range(5.0, 5000.0)]
        [Display(Name = "2. Victoria Temprana T1: Meta ($)", Description = "Ganancia mínima en el Trade 1 para apagar el bot ($450 ES / $45 MES)", GroupName = "10. Victoria Temprana Trade 1", Order = 2)]
        public double EarlyWinT1GoalDollars { get; set; }
        #endregion

        #region Propiedades Sistema de Alertas Sonoras
        [NinjaScriptProperty]
        [Display(Name = "1. Activar Alertas Sonoras", Description = "Activa notificaciones sonoras nativas de apertura, cierres y cuarentenas", GroupName = "11. Notificaciones Sonoras", Order = 1)]
        public bool UseSoundAlerts { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "2. Sonido Apertura RTH (9:50 AM)", Description = "Archivo .wav en C:\\Program Files\\NinjaTrader 8\\sounds\\", GroupName = "11. Notificaciones Sonoras", Order = 2)]
        public string SoundRthOpen { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "3. Sonido Victoria Temprana (A Esquiar ⛷️)", Description = "Archivo .wav para victoria temprana o meta cerrada", GroupName = "11. Notificaciones Sonoras", Order = 3)]
        public string SoundEarlyWin { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "4. Sonido Cortacircuito / Candado", Description = "Archivo .wav para apagado por límite de pérdida o piso alcanzado", GroupName = "11. Notificaciones Sonoras", Order = 4)]
        public string SoundDailyLock { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "5. Sonido Corte Mediodía (12:00 PM)", Description = "Archivo .wav para apagado por fin de turno de mediodía", GroupName = "11. Notificaciones Sonoras", Order = 5)]
        public string SoundLunchCutoff { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "6. Sonido Inicio Cuarentena (10 min)", Description = "Archivo .wav al activar Cuarentena de Saciedad tras victoria >= $180", GroupName = "11. Notificaciones Sonoras", Order = 6)]
        public string SoundQuarantineStart { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "7. Sonido Fin Cuarentena (Rearme)", Description = "Archivo .wav cuando transcurren los 10 min y el bot queda listo", GroupName = "11. Notificaciones Sonoras", Order = 7)]
        public string SoundQuarantineEnd { get; set; }

        private void PlayStrategySound(string soundFile)
        {
            if (!UseSoundAlerts || string.IsNullOrEmpty(soundFile)) return;
            try
            {
                string fullPath = soundFile;
                if (!System.IO.Path.IsPathRooted(fullPath))
                {
                    fullPath = System.IO.Path.Combine(NinjaTrader.Core.Globals.InstallDir, "sounds", soundFile);
                }
                if (System.IO.File.Exists(fullPath))
                {
                    PlaySound(fullPath);
                }
            }
            catch (Exception)
            {
                // Silencioso ante excepciones de audio para no interrumpir el tick
            }
        }
        [NinjaScriptProperty]
        [Display(Name = "Exportar a Journal Web", Description = "Checkbox maestro de solo lectura: true = envía campañas y días $0.00 al Journal Web automáticamente (por defecto FALSE para no contaminar pruebas experimentales).", GroupName = "12. Integración Journal Web", Order = 1)]
        public bool EnableJournalExport { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "URL Ingest HTTP", Description = "Endpoint HTTP de TradingJournalWeb (por defecto http://localhost:3000/api/ingest).", GroupName = "12. Integración Journal Web", Order = 2)]
        public string JournalEndpointUrl { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Carpeta Respaldo Inbox", Description = "Carpeta local donde se guardan JSON si el servidor Web está apagado.", GroupName = "12. Integración Journal Web", Order = 3)]
        public string JournalInboxPath { get; set; }
        #endregion

        #region Integración Solo Lectura con Journal Web (Opción B + C)
        private void PrintAndBuffer(string message)
        {
            Print(message);
            if (journalExporter != null)
            {
                journalExporter.AppendLogLine(message);
            }
        }

        private Dictionary<string, object> BuildJournalSessionParameters()
        {
            return new Dictionary<string, object>
            {
                { "Contracts", Contracts },
                { "StartTime", StartTime },
                { "StopEntriesTime", StopEntriesTime },
                { "ForceCloseTime", ForceCloseTime },
                { "UseDailyManagement", UseDailyManagement },
                { "UseTier1LunchCutoff", UseTier1LunchCutoff },
                { "Tier1CutoffTime", Tier1CutoffTime },
                { "UseEarlyWinT1", UseEarlyWinT1 },
                { "EarlyWinT1GoalDollars", EarlyWinT1GoalDollars },
                { "RatchetEnabled", RatchetEnabled },
                { "CascadaEnabled", CascadaEnabled },
                { "RatchetMinSwingDepthPercent", RatchetMinSwingDepthPercent },
                { "RatchetEmaMinSeparationPercent", RatchetEmaMinSeparationPercent },
                { "RatchetEmaMinSlopeThreshold", RatchetEmaMinSlopeThreshold },
                { "RatchetMaxSeparationPercent", RatchetMaxSeparationPercent },
                { "RatchetMaxSlTicks", RatchetMaxSlTicks },
                { "RatchetMinTemaSlope", RatchetMinTemaSlope },
                { "RatchetRequireOriginZoneOnly", RatchetRequireOriginZoneOnly },
                { "RatchetCajeroTargetTicks", RatchetCajeroTargetTicks },
                { "RatchetGlobalBeEnabled", RatchetGlobalBeEnabled },
                { "RatchetEarlySwingAbortEnabled", RatchetEarlySwingAbortEnabled },
                { "RatchetAbortoCunaEnabled", RatchetAbortoCunaEnabled },
                { "RatchetCandleConfirmMode", RatchetCandleConfirmMode.ToString() },
                { "RatchetAllowMiddleZone", RatchetAllowMiddleZone },
                { "RatchetMaxSeparationOverridePct", RatchetMaxSeparationOverridePct },
                { "RatchetMinPreMidlineTicks", RatchetMinPreMidlineTicks },
                { "RatchetMinRoomToBand35Ticks", RatchetMinRoomToBand35Ticks },
                { "RatchetUseMidlineSlInMiddleZone", RatchetUseMidlineSlInMiddleZone },
                { "RatchetC1TpAtBand175", RatchetC1TpAtBand175 },
                { "RatchetC1MfeBeEnabled", RatchetC1MfeBeEnabled },
                { "RatchetModern3ContractsMode", RatchetModern3ContractsMode },
                { "ExtremoEnabled", ExtremoEnabled },
                { "ExtremoEmaMode", ExtremoEmaMode.ToString() },
                { "ExtremoMaxAdx", ExtremoMaxAdx },
                { "ExtremoMaxChannelSlope", ExtremoMaxChannelSlope },
                { "ExtremoTargetMode", ExtremoTargetMode.ToString() },
                { "CascadaModoOperativo", CascadaModoOperativo.ToString() },
                { "CascadaStartTime", CascadaStartTime },
                { "CascadaSlopeTriggerThreshold", CascadaSlopeTriggerThreshold }
            };
        }

        private void CaptureExtremoEntrySnapshot(
            MarketPosition pos,
            double adxVal,
            double midlineSlope,
            double roomTicks,
            double slPrice)
        {
            if (journalExporter == null || !journalExporter.Enabled)
                return;

            bool isLong = (pos == MarketPosition.Long);
            activeCampaignSetupName = "Extremo";
            activeCampaignDirection = isLong ? "LONG" : "SHORT";

            activeCampaignTelemetry = new Dictionary<string, object>
            {
                { "ace", "As5_ExtremoExtremo" },
                { "adx14", Math.Round(adxVal, 2) },
                { "midlineSlope", Math.Round(midlineSlope, 4) },
                { "roomToTargetTicks", Math.Round(roomTicks, 1) },
                { "initialSlPrice", Math.Round(slPrice, 2) },
                { "emaFilterMode", ExtremoEmaMode.ToString() },
                { "targetMode", ExtremoTargetMode.ToString() },
                { "plannedContracts", 1 }
            };

            activeCampaignAutoTags = new List<string>();
            activeCampaignContextNote = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "[Auto NT8 · CascadaVega v{0}] Extremo a Extremo {1} (1 cto) | ADX: {2:F1} | Pend Midline: {3:+0.0000;-0.0000;0.0000} | Pista: {4:F1}tk | SL: {5:F2}.",
                STRATEGY_VERSION,
                activeCampaignDirection,
                adxVal,
                midlineSlope,
                roomTicks,
                slPrice);
        }

        private void CaptureCascadaRatchetEntrySnapshot(
            MarketPosition pos,
            string zoneLabel,
            double depthPct,
            double emaSepPct,
            double ema200Slope,
            double persecutionPct,
            double baseSwingSepTicks,
            double midlineDistTicks,
            double midlineSlope,
            double temaSlope,
            double slPrice)
        {
            if (journalExporter == null || !journalExporter.Enabled)
                return;

            bool isLong = (pos == MarketPosition.Long);
            activeCampaignSetupName = "Ratchet";
            activeCampaignDirection = isLong ? "LONG" : "SHORT";

            activeCampaignTelemetry = new Dictionary<string, object>
            {
                { "ace", "As3_Ratchet" },
                { "zone", zoneLabel },
                { "swingDepthPercent", Math.Round(depthPct, 3) },
                { "emaSeparationPercent", Math.Round(emaSepPct, 3) },
                { "ema200Slope", Math.Round(ema200Slope, 4) },
                { "persecutionPercent", Math.Round(persecutionPct, 3) },
                { "baseSwingSepTicks", Math.Round(baseSwingSepTicks, 1) },
                { "midlineDistTicks", Math.Round(midlineDistTicks, 1) },
                { "midlineSlope", Math.Round(midlineSlope, 4) },
                { "tema9Slope", Math.Round(temaSlope, 4) },
                { "initialSlPrice", Math.Round(slPrice, 2) },
                { "plannedContracts", activeTradeContracts },
                { "consecutiveLossesAtEntry", consecutiveLosses }
            };

            List<string> tags = new List<string>();
            if ((isLong && midlineSlope < 0) || (!isLong && midlineSlope > 0))
                tags.Add("#midline-en-contra");

            activeCampaignAutoTags = tags;
            activeCampaignContextNote = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "[Auto NT8 · CascadaVega v{0}] Ratchet {1} ({2} cto(s)) | Origen: {3} ({4:F1}% prof) | EMA200 sep: {5:F1}% pend: {6:+0.0000;-0.0000;0.0000} | Midline pend: {7:+0.0000;-0.0000;0.0000} | SL: {8:F2}.",
                STRATEGY_VERSION,
                activeCampaignDirection,
                activeTradeContracts,
                zoneLabel,
                depthPct,
                emaSepPct,
                ema200Slope,
                midlineSlope,
                slPrice);
        }

        private void CaptureCascadaSurferEntrySnapshot(
            MarketPosition pos,
            bool isSecondTicket,
            double midlineSlope,
            double temaLinRegSlope,
            double outside35Ticks)
        {
            if (journalExporter == null || !journalExporter.Enabled)
                return;

            bool isLong = (pos == MarketPosition.Long);
            activeCampaignSetupName = "Cascada";
            activeCampaignDirection = isLong ? "LONG" : "SHORT";
            activeCampaignIsSecondTicket = isSecondTicket;

            activeCampaignTelemetry = new Dictionary<string, object>
            {
                { "ace", "As4_Cascada50" },
                { "isSecondTicket", isSecondTicket },
                { "midlineSlope", Math.Round(midlineSlope, 4) },
                { "tema9LinRegSlope", Math.Round(temaLinRegSlope, 4) },
                { "outsideBigBandTicks", Math.Round(outside35Ticks, 1) },
                { "enteredOutsideBigBand", cascadaEnteredOutside },
                { "plannedContracts", activeTradeContracts }
            };

            List<string> tags = new List<string>();
            if (isSecondTicket)
                tags.Add("#segundo-boleto");

            activeCampaignAutoTags = tags;
            activeCampaignContextNote = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "[Auto NT8 · CascadaVega v{0}] Cascada {1} ({2}) | Pend Midline: {3:+0.0000;-0.0000;0.0000} | TEMA LinReg: {4:+0.0000;-0.0000;0.0000} | Afuera 3.5: {5:F1}tk.",
                STRATEGY_VERSION,
                activeCampaignDirection,
                isSecondTicket ? "2do Boleto" : "Disparo 1",
                midlineSlope,
                temaLinRegSlope,
                outside35Ticks);
        }

        private void ExportPendingCascadaCampaignForJournal()
        {
            if (journalExporter == null || !journalExporter.Enabled || State != State.Realtime)
                return;
            if (SystemPerformance == null || SystemPerformance.AllTrades == null)
                return;
            if (SystemPerformance.AllTrades.Count <= lastJournalExportedTradeCount)
                return;

            List<JournalLegRecord> legs = new List<JournalLegRecord>();
            double netTotal = 0.0;
            double commTotal = 0.0;
            double maeMax = 0.0;
            double mfeMax = 0.0;
            List<string> exitNames = new List<string>();
            string fallbackDir = activeCampaignDirection;

            for (int i = lastJournalExportedTradeCount; i < SystemPerformance.AllTrades.Count; i++)
            {
                Trade t = SystemPerformance.AllTrades[i];
                if (t == null || t.Entry == null || t.Exit == null)
                    continue;

                fallbackDir = (t.Entry.MarketPosition == MarketPosition.Short) ? "SHORT" : "LONG";
                int bars = Math.Max(1, (t.Exit.BarIndex - t.Entry.BarIndex) + 1);
                double comm = t.Commission + t.Fee;

                legs.Add(new JournalLegRecord
                {
                    EntryName  = string.IsNullOrWhiteSpace(t.Entry.Name) ? activeCampaignSetupName : t.Entry.Name,
                    ExitName   = string.IsNullOrWhiteSpace(t.Exit.Name) ? "Exit_CascadaVega" : t.Exit.Name,
                    Qty        = Math.Max(1, t.Quantity),
                    EntryPrice = t.Entry.Price,
                    ExitPrice  = t.Exit.Price,
                    EntryTime  = t.Entry.Time,
                    ExitTime   = t.Exit.Time,
                    NetPnl     = t.ProfitCurrency,
                    Commission = comm,
                    Bars       = bars,
                    Mae        = t.MaeCurrency,
                    Mfe        = t.MfeCurrency
                });

                netTotal += t.ProfitCurrency;
                commTotal += comm;
                if (t.MaeCurrency > maeMax) maeMax = t.MaeCurrency;
                if (t.MfeCurrency > mfeMax) mfeMax = t.MfeCurrency;
                if (!string.IsNullOrWhiteSpace(t.Exit.Name) && !exitNames.Contains(t.Exit.Name))
                    exitNames.Add(t.Exit.Name);
            }

            lastJournalExportedTradeCount = SystemPerformance.AllTrades.Count;
            if (legs.Count == 0)
                return;

            // Evaluar auto-tag objetivo #c1-cobra-c2-be (sin duplicar tags de salida ni aborto subjetivo)
            List<string> finalTags = activeCampaignAutoTags != null
                ? new List<string>(activeCampaignAutoTags)
                : new List<string>();

            if (legs.Count >= 2 && (activeCampaignGlobalBeFired || ratchetGlobalBeActivated) && legs[0].NetPnl > 0)
            {
                for (int k = 1; k < legs.Count; k++)
                {
                    if (legs[k].NetPnl <= 5.0)
                    {
                        if (!finalTags.Contains("#c1-cobra-c2-be"))
                            finalTags.Add("#c1-cobra-c2-be");
                        break;
                    }
                }
            }

            if (activeCampaignIsSecondTicket && !finalTags.Contains("#segundo-boleto"))
                finalTags.Add("#segundo-boleto");

            string rawLog = journalExporter.ConsumeCampaignLog();
            string baseNote = string.IsNullOrEmpty(activeCampaignContextNote)
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "[Auto NT8 · CascadaVega v{0}] {1} {2} ({3} pata(s)).", STRATEGY_VERSION, activeCampaignSetupName, fallbackDir, legs.Count)
                : activeCampaignContextNote;

            string autoNote = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0}\nResultado: {1} ({2:+$0.00;-$0.00;$0.00} USD netos | {3} pata(s)) | Com: ${4:F2} | MAE máx: ${5:F2} / MFE máx: ${6:F2}.",
                baseNote,
                string.Join(" + ", exitNames),
                netTotal,
                legs.Count,
                commTotal,
                maeMax,
                mfeMax);

            JournalCampaignData camp = new JournalCampaignData
            {
                SetupName   = activeCampaignSetupName,
                Direction   = fallbackDir,
                Legs        = legs,
                Telemetry   = activeCampaignTelemetry,
                RawLog      = rawLog,
                Tags        = finalTags,
                TraderNotes = autoNote
            };

            journalExporter.ExportCampaignAsync(camp, true);
            activeCampaignTelemetry      = null;
            activeCampaignAutoTags       = new List<string>();
            activeCampaignContextNote    = string.Empty;
            activeCampaignGlobalBeFired  = false;
            activeCampaignIsSecondTicket = false;
        }
        #endregion
        #endregion
    }
}
