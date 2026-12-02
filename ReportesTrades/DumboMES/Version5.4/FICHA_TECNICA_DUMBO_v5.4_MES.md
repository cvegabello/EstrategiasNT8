# Ficha Técnica - Equipo Dumbo v5.4 ("Edición Acero - Elefantes con Orejas de Acero")

La **Versión 5.4** consolida todas las mejoras validadas empíricamente en Playback (5, 16, 17 y 30 de Noviembre), limpiando código experimental descartado y fijando los estándares definitivos de **Tick610_DumboES**.

---

## 1. Arquitectura Definitiva Validada (v5.4)

1. **Disparador Ticket 1 con Puerto 50% (`MinBarPctInsideChannel = 50%`):**
   * Exige que al menos el 50% de la vela previa haya visitado el interior de la Banda Azul antes de armar un nuevo ciclo.
2. **Candado Macro EMA 200 en T1 (`MinEmaDistanceFromBigBandTicks = 10` ticks):**
   * Al momento exacto de disparar Ticket 1, además de las 40 barras en el abismo y pendiente a favor, exige separación $\ge 10$ ticks entre la `EMA 200` y la banda externa del Canal Grande (`3.5 ATR`).
   * *Validado empíricamente:* Eliminó los perdedores tardíos/pegados del 5 de Nov (`-$46.30` $\rightarrow$ **+$465.15**), 16 de Nov (`-$41.30` $\rightarrow$ **+$94.80**) y 30 de Nov (`$0.00`).
3. **Stop Loss Clásico de T1 en Línea Blanca (`Midline` $\pm 3$ ticks):**
   * Se retira el experimento de SL ceñido en Línea Azul por pendiente, comprobándose que el respiro estructural hasta la Línea Blanca (EMA 52) evita estrangulamientos prematuros en retrocesos sanos (+$165.05 de diferencia en 5 Nov y +$32.55 en 17 Nov).
4. **Cuarentena en 0 Minutos por Defecto (`QuarantineMinutes = 0`):**
   * Al haber filtrado estructuralmente con el **Puerto 50%** y el candado **EMA >= 10 ticks**, se elimina la ceguera ciega por reloj de 2 minutos.
5. **Campaña de Relevos Pacientes (`RelayCooldownBars = 3` + T4+ Trailing Escudo `$20` USD):**
   * Descanso de 3 barras post-TP, SL de T2/T3 en Línea Azul $\pm 1$ tick, y Trailing Escudo `$20 USD` (`16 ticks`) desde T4+.

---

## 2. Resumen de Configuración Estándar v5.4 (MES / ES)

* **Versión:** `v5.4`
* **Horario:** `09:35:00` – `15:45:00` (Cierre forzoso `16:00:00`)
* **Puerto Mínimo T1:** `50%` en Banda Azul `1.75`
* **Distancia Mínima EMA 200 a Banda 3.5 (T1):** `10` ticks (`>= 10`)
* **SL T1:** Banda Media `52 EMA` (Línea Blanca) $\pm$ `3` ticks
* **Relevos T2 / T3:** Meta `$30 MES / $300 ES`, distancia `30` ticks, SL en Banda Azul
* **Relevos T4+:** Meta `$20 MES / $200 ES`, distancia `35` ticks, Trailing Escudo `$20 USD`
* **Cuarentena de Saciedad:** `0` minutos por defecto
