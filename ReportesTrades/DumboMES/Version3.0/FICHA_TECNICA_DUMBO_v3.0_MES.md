# Ficha Técnica - Equipo Dumbo v4.0 (Despegue Temprano Banda Azul 1.75)

![Equipo Dumbo - Relevo en Equipo](EquipoDumboRelevos.jpg)

## 1. Identidad de la Versión
* **Nombre de la Estrategia:** `Tick610_DumboES` (v4.0 MES / ES - "Despegue Temprano Banda Azul")
* **Archivo Fuente:** `\Custom\Strategies\Tick610\Tick610_DumboES.cs`
* **Instrumento Primario:** Micro E-mini S&P 500 (`MES`)
* **Instrumento Secundario (Auto-Escalable):** E-mini S&P 500 (`ES`)
* **Tipo de Gráfica:** 610 Ticks (Barras Transaccionales OHLC)
* **Tick Size:** 0.25 ($1.25 USD por tick en MES / $12.50 USD en ES)
* **Horario Operativo:** RTH Estricto (09:35 AM EST hasta 04:00 PM EST, cortes de entrada a las 03:45 PM EST)
* **Interfaz de Control:** Botón de Pánico WPF en Gráfica + Atajo de Teclado `Ctrl + Espacio` (Inicia en PAUSA en tiempo real)

---

## 2. Concepto y Filosofía de Trading: El Despegue Temprano (ELI5)
En la versión 4.0 descubrimos que Dumbo es mucho más grande y veloz de lo que pensábamos: **no necesita esperar a que el precio ya esté en la estratósfera externa (Banda 3.5 gris) para subirnos al vuelo**. Ahora, el despegue se toma con mayor impulso y desde más temprano cuando el precio sale de la **Banda Pequeña 1.75 (Línea Azul)**:

1. **Ticket 1 (El Despegue Temprano desde la Banda Azul 1.75):**
   * **Banda Gatillo Configurable:** Por defecto dispara al despegarse de la **Banda Azul 1.75** (`BandaGatillo = BandaAzul175`), manteniendo la opción de volver a la clásica Banda Grande 3.5 mediante el selector en propiedades.
   * **Filtro Macro EMA 200 Intacto:** La EMA 200 sigue exigiendo madurez absoluta macro ($\ge 40$ barras continuas en el abismo opuesto de la Banda 3.5 exterior) garantizando que no se entre en rangos laterales ni falsas roturas.
   * **Pausa Táctica de Confirmación:** Si el precio ya venía flotando afuera antes de que la EMA 200 cumpliera sus 40 barras, espera a la barra 41 para confirmar. Si la EMA ya venía con > 40 barras, dispara de inmediato.
   * **Stop Loss Dinámico con Colchón de 3 Ticks (v4.0):** Anclado a 3 ticks detrás de la Banda Media viva (`keltnerBig.Midline[0] ± 3tk`), dándole el respiro perfecto comprobado para no ser sacado por mechazos antes de alcanzar los $60 USD.
   * Cobra con **TP Limit a +$60.00 USD** ($600 ES = 48 ticks).
2. **Ticket 2 y 3 (Relevos Quirúrgicos a $30 USD medidos desde Banda Gatillo):**
   * **Descanso Táctico de 3 Barras:** Al cobrar el TP, el bot da un respiro de 3 barras completas (`RelayCooldownBars = 3`) permitiendo que los rebotes naturales sucedan fuera de posición.
   * **Distancias y SL anclados a la Banda Gatillo:** Exige distancia $\ge 30$ ticks desde la Banda Gatillo seleccionada (Banda Azul 1.75) y confirmación de fuerza en TEMA 9.
   * Cobra con **TP Limit a +$30.00 USD** cada uno ($300 ES = 24 ticks).
   * **Stop Loss Escalonado Dinámico (Opción B):** Trailing anclado a la Banda Gatillo activa, con avances de +12tk ($\ge 35$tk) y +20tk ($\ge 40$tk).
3. **Ticket 4 en adelante (El Gotero Blindado con Peaje Caro de 35 ticks):**
   * Exige peaje de $\ge 35$ ticks fuera de Banda Gatillo. TP de **+$20.00 USD** con SL ceñido a **+12 ticks adelante** de Banda Gatillo para blindar las ganancias acumuladas.
4. **Cuarentena de Saciedad (0 minutos por defecto):**
   * Gobernada de forma nativa por las 3 barras de enfriamiento estructurales.

---

## 3. Parámetros Nativos de Fábrica (Micro MES v4.0)

### A. Gestión de Posición
* **Contratos:** 1 contrato (`Contracts = 1`). Monocontrato puro.
* **Modo de Ejecución:** `Calculate.OnBarClose`.

### B. Gatillos y Filtros (v4.0)
* **Banda Gatillo de Entrada:** `BandaAzul175` (Banda Pequeña 1.75 - Línea Azul por defecto).
* **Velas Flotando Requeridas (T1):** 3 velas consecutivas fuera de Banda Gatillo.
* **Separación Mínima (T1):** $\ge 12$ ticks por fuera de Banda Gatillo.
* **Colchón Respiro SL Banda Media T1:** **3 ticks** (`SlBufferTicks = 3` - v4.0 Default).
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
* **Distancia Mínima Relevos T2/T3:** $\ge 30$ ticks desde Banda Gatillo.
* **Distancia Mínima Relevos T4+ (El Peaje Caro):** $\ge 35$ ticks desde Banda Gatillo.

### D. Stop Loss Dinámico y Protección v4.0
* **SL Dinámico Ticket 1:** 3 ticks detrás de la Banda Media viva (`keltnerBig.Midline[0]`).
* **Umbral Stage 1 (T2/T3):** 35 ticks $\rightarrow$ SL a +12 ticks adelante de Banda Gatillo.
* **Umbral Stage 2 (T2/T3):** 40 ticks $\rightarrow$ SL a +20 ticks adelante de Banda Gatillo.
* **Avance SL en Ticket 4+ (T4+):** +12 ticks por delante de Banda Gatillo (`Ticket4PlusSlAdvanceTicks = 12`).
* **Stop Catastrófico Máximo:** 80 ticks (20 puntos = $100 USD MES / $1000 ES).
* **Cuarentena de Saciedad:** 0 minutos por defecto (`QuarantineMinutes = 0`).
