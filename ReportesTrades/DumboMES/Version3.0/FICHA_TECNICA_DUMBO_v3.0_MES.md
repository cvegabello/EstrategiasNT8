# Ficha Técnica - Equipo Dumbo v4.1 (Re-armado Estricto T1 & Paciencia Relevos)

![Equipo Dumbo - Relevo en Equipo](EquipoDumboRelevos.jpg)

## 1. Identidad de la Versión
* **Nombre de la Estrategia:** `Tick610_DumboES` (v4.1 MES / ES - "Re-armado Estricto T1 & Paciencia en Relevos")
* **Archivo Fuente:** `\Custom\Strategies\Tick610\Tick610_DumboES.cs`
* **Instrumento Primario:** Micro E-mini S&P 500 (`MES`)
* **Instrumento Secundario (Auto-Escalable):** E-mini S&P 500 (`ES`)
* **Tipo de Gráfica:** 610 Ticks (Barras Transaccionales OHLC)
* **Tick Size:** 0.25 ($1.25 USD por tick en MES / $12.50 USD en ES)
* **Horario Operativo:** RTH Estricto (09:35 AM EST hasta 04:00 PM EST, cortes de entrada a las 03:45 PM EST)
* **Interfaz de Control:** Botón de Pánico WPF en Gráfica + Atajo de Teclado `Ctrl + Espacio` (Inicia en PAUSA en tiempo real)

---

## 2. Concepto y Filosofía de Trading: El Ciclo de Vida Puro (ELI5)
En la versión 4.1 resolvemos la frontera entre un **despegue inicial genuino (T1)** y la **continuación de la ola (Relevos T2+)**:

1. **Ticket 1 (El Auténtico Despegue con Re-armado Estricto):**
   * **Re-armado Obligatorio en el Canal (`isT1Armed`):** Un T1 únicamente puede nacer si el precio estuvo previamente **adentro del canal** (tocando o cerrando dentro de la Banda Azul 1.75).
   * Al disparar un T1, la pistola de T1 queda **desarmada**. Si el trade termina (en TP o SL) y el precio sigue flotando extendido por fuera, **NUNCA volverá a disparar un T1 en zonas sobreextendidas o techos/fondos agotados**.
   * Para volver a disparar otro T1, el precio debe obligatoriamente retroceder y reingresar al canal para volver a re-armar la pistola.
   * **Stop Loss Dinámico con Colchón de 3 Ticks:** Anclado a 3 ticks detrás de la Banda Media viva (`keltnerBig.Midline[0] ± 3tk`).
   * Cobra con **TP Limit a +$60.00 USD** ($600 ES = 48 ticks).

2. **Ticket 2 y 3 (Paciencia Activa en Relevos - Ventana de hasta 10 Barras):**
   * Al cobrar el TP de T1, el bot entra a su **descanso táctico de 3 barras** (`RelayCooldownBars = 3`).
   * **Paciencia Activa (Opción 2):** Si durante o después del descanso el precio produce un retroceso temporal (ej. velas verdes en short que doblan la TEMA 9 o reducen distancia), el bot **NO aborta la campaña de inmediato** ni resetea para forzar un T1 falso. Se mantiene en acecho paciente durante una ventana de hasta **10 barras** (`RelayMaxWaitBars = 10`).
   * Si en esa ventana de 10 barras la ola retoma su inercia a favor (TEMA 9 a favor + distancia $\ge 30$ ticks): **¡Pasa el testigo como T2!** Con su TP quirúrgico más cercano (+24 ticks = $30 USD) y SL escalonado anclado a la banda.
   * **Cancelación Sana por Reingreso:** Si el precio retrocede profundamente y toca o cruza la Banda Gatillo hacia adentro, la campaña de relevos se cierra sanamente sin operar en contra, protegiendo el 100% de lo ganado.
   * Si pasan las 10 barras de paciencia sin que el mercado retome fuerza, la ventana expira pacíficamente protegiendo el botín.

3. **Ticket 4 en adelante (El Gotero Blindado con Peaje Caro de 35 ticks):**
   * Exige peaje de $\ge 35$ ticks fuera de Banda Gatillo. TP de **+$20.00 USD** con SL ceñido a **+12 ticks adelante** de Banda Gatillo para blindar las ganancias acumuladas.

4. **Cuarentena de Saciedad (0 minutos por defecto):**
   * Gobernado de forma nativa por el ciclo de re-armado en el canal y las barras estructurales.

---

## 3. Parámetros Nativos de Fábrica (Micro MES v4.1)

### A. Gestión de Posición
* **Contratos:** 1 contrato (`Contracts = 1`). Monocontrato puro.
* **Modo de Ejecución:** `Calculate.OnBarClose`.

### B. Gatillos y Filtros (v4.1)
* **Banda Gatillo de Entrada:** `BandaAzul175` (Banda Pequeña 1.75 - Línea Azul por defecto).
* **Re-armado Estricto T1:** Exige tocar/cerrar dentro de la banda antes de habilitar nuevo T1.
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
* **Ventana Máxima de Paciencia en Relevos:** **10 barras** (`RelayMaxWaitBars = 10` - v4.1).
* **Distancia Mínima Relevos T2/T3:** $\ge 30$ ticks desde Banda Gatillo.
* **Distancia Mínima Relevos T4+ (El Peaje Caro):** $\ge 35$ ticks desde Banda Gatillo.

### D. Stop Loss Dinámico y Protección v4.1
* **SL Dinámico Ticket 1:** 3 ticks detrás de la Banda Media viva (`keltnerBig.Midline[0]`).
* **Umbral Stage 1 (T2/T3):** 35 ticks $\rightarrow$ SL a +12 ticks adelante de Banda Gatillo.
* **Umbral Stage 2 (T2/T3):** 40 ticks $\rightarrow$ SL a +20 ticks adelante de Banda Gatillo.
* **Avance SL en Ticket 4+ (T4+):** +12 ticks por delante de Banda Gatillo (`Ticket4PlusSlAdvanceTicks = 12`).
* **Stop Catastrófico Máximo:** 80 ticks (20 puntos = $100 USD MES / $1000 ES).
* **Cuarentena de Saciedad:** 0 minutos por defecto (`QuarantineMinutes = 0`).
