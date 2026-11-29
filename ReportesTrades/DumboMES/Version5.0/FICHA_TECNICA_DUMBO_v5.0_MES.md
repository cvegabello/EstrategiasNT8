# Ficha Técnica - Equipo Dumbo v5.0 (Ciclo de Vida Perfecto)

![Equipo Dumbo - Relevo en Equipo](EquipoDumboRelevos.jpg)

## 1. Identidad de la Versión
* **Nombre de la Estrategia:** `Tick610_DumboES` (v5.0 MES / ES - "Ciclo de Vida Perfecto: T1 de Puerto & Relevos Pacientes con SL en Línea Azul")
* **Archivo Fuente:** `\Custom\Strategies\Tick610\Tick610_DumboES.cs`
* **Instrumento Primario:** Micro E-mini S&P 500 (`MES`)
* **Instrumento Secundario (Auto-Escalable):** E-mini S&P 500 (`ES`)
* **Tipo de Gráfica:** 610 Ticks (Barras Transaccionales OHLC)
* **Tick Size:** 0.25 ($1.25 USD por tick en MES / $12.50 USD en ES)
* **Horario Operativo:** RTH Estricto (09:35 AM EST hasta 04:00 PM EST, cortes de entrada a las 03:45 PM EST)
* **Interfaz de Control:** Botón de Pánico WPF en Gráfica + Atajo de Teclado `Ctrl + Espacio` (Inicia en PAUSA en tiempo real)

---

## 2. Concepto y Filosofía de Trading: El Ciclo de Vida Perfecto (ELI5)
En la versión 5.0 se erradica para siempre la confusión entre un despegue inicial y la continuación de una ola:

1. **Ticket 1 (El Explorador de Salida de Puerto):**
   * **Boleto de Puerto Obligatorio (`hasPriceBeenInsideChannel`):** T1 **SOLO puede nacer si el precio estuvo previamente adentro del canal** (entre la Banda Azul Superior e Inferior).
   * **Bloqueo Total Durante la Ola (`isWaveActive = true`):** En cuanto T1 cobra su TP, **T1 se apaga**. Queda prohibido abrir nuevos T1s por fuera en suelos o techos agotados.
   * **Stop Loss Vivo en Banda Media:** Anclado a la Banda Media viva (52 EMA) $\pm$ **3 ticks de colchón** (`SlBufferTicks = 3`).
   * Cobra con **TP Limit a +$60.00 USD** ($600 ES = 48 ticks).

2. **Tickets 2 y 3 (Los Relevos Quirúrgicos con SL en Línea Azul):**
   * **Paciencia durante toda la Ola:** Al cobrar el TP de T1 (o T2), el bot da sus 3 barras de descanso táctico. Si en ese momento hay un retroceso transitorio (velas en contra que doblan la TEMA 9), **el bot NO aborta la campaña**: se mantiene en acecho paciente durante toda la ola.
   * **Gatillo de Inercia:** En el instante en que la micro-tendencia vuelve a acelerar a favor (**TEMA 9 a favor + distancia $\ge 30$ ticks desde la Banda Azul**): **¡Pasa el testigo como T2/T3!**
   * **TP Rápido:** Cosecha rápida de **+$30.00 USD** (+24 ticks = 6 puntos).
   * **Stop Loss con Respiro Estructural en Línea Azul (Sin Asfixia):**
     * El Stop Loss de T2 y T3 vive **directamente en la Banda Azul 1.75 $\pm$ 1 tick de respiro**.
     * Ya no se adelanta artificialmente a +12tk o +20tk, permitiendo que las micro-fluctuaciones de la tendencia respiren libremente sin asfixiar el trade antes de cobrar los $30 USD.

3. **Ticket 4 en adelante (El Gotero Blindado):**
   * Exige peaje de $\ge 35$ ticks. TP de **+$20.00 USD** con SL ceñido a **+12 ticks adelante de la Banda Azul** para blindar las ganancias acumuladas.

4. **Fin Natural de la Ola:**
   * La carrera de relevos **SOLO termina si el precio retrocede profundamente y reingresa al interior de la Banda Azul**.
   * En ese momento se cierra la ola, se asegura el 100% de la ganancia acumulada y se habilita el sistema para el próximo T1 genuino.

---

## 3. Parámetros Nativos de Fábrica (Micro MES v5.0)

### A. Gestión de Posición
* **Contratos:** 1 contrato (`Contracts = 1`). Monocontrato puro.
* **Modo de Ejecución:** `Calculate.OnBarClose`.

### B. Gatillos y Filtros (v5.0)
* **Banda Gatillo de Entrada:** `BandaAzul175` (Banda Pequeña 1.75 - Línea Azul por defecto).
* **Velas Flotando Requeridas (T1):** 3 velas consecutivas fuera de Banda Gatillo.
* **Separación Mínima (T1):** $\ge 12$ ticks por fuera de Banda Gatillo.
* **Colchón Respiro SL Banda Media T1:** **3 ticks** (`SlBufferTicks = 3`).
* **Barras EMA 200 en Abismo:** $\ge 40$ barras continuas fuera de Banda 3.5 opuesta.
* **Pausa Táctica de Confirmación (T1):** Activa cuando precio flotaba antes de la barra 40 de EMA.
* **Alerta Sonora EMA 40b:** `Ding.wav`.
* **Alerta Visual EMA 40b:** Flecha y texto dorado en barra 40.
* **Pendiente EMA 200 Macro:** Activa (`EmaSlopeLookback = 3`).
* **Pendiente TEMA 9 Micro (T1 y Relevos):** Activa (`TemaPeriod = 9`, `TemaSlopeLookback = 2`).

### C. Metas de Take Profit y Relevos
* **TP Limit Ticket 1:** +$60.00 USD (48 ticks).
* **TP Limit Tickets 2 y 3:** +$30.00 USD (24 ticks).
* **TP Limit Tickets 4+:** +$20.00 USD (16 ticks).
* **Barras de Descanso entre Relevos:** 3 barras (`RelayCooldownBars = 3`).
* **Paciencia en Relevos:** Activa durante toda la ola mientras el precio siga fuera de Banda Azul.
* **Distancia Mínima Relevos T2/T3:** $\ge 30$ ticks desde Banda Gatillo.
* **Distancia Mínima Relevos T4+ (El Peaje Caro):** $\ge 35$ ticks desde Banda Gatillo.

### D. Stop Loss Dinámico y Protección v5.0
* **SL Dinámico Ticket 1:** 3 ticks detrás de la Banda Media viva (`keltnerBig.Midline[0]`).
* **SL Relevos (T2/T3):** En la Banda Azul 1.75 $\pm 1$ tick (Respiro Estructural Completo).
* **SL Ticket 4+ (T4+):** +12 ticks ceñido por delante de Banda Azul (Blindaje).
* **Stop Catastrófico Máximo:** 80 ticks (20 puntos = $100 USD MES / $1000 ES).
* **Cuarentena de Saciedad:** 0 minutos por defecto (`QuarantineMinutes = 0`).
