# Bitácora de Pruebas y Desempeño - Equipo Dumbo v4.0 (Micro MES - "Despegue Temprano")

Esta bitácora documenta las pruebas en Historical Playback de la **Campaña de Relevos en Equipo Monocontrato** de **Dumbo v4.0** en futuros del Micro E-mini S&P 500 (**MES**) en gráfica de **610 Ticks**.

---

## 1. Novedades y Arquitectura v4.0 (Despegue Temprano Banda Azul 1.75)
1. **Gatillo en Banda Pequeña 1.75 (Línea Azul por Defecto):**
   * Dispara el despegue inicial (Ticket 1) cuando el precio rompe y flota por fuera de la **Banda Azul 1.75**, capturando el impulso desde el inicio de la expansión de volatilidad antes de que el precio llegue a la Banda 3.5.
   * Incluye selector configurable `BandaGatillo` para elegir entre `BandaAzul175` (default v4.0) y `BandaGrande35` (clásica).
2. **Filtro Macro EMA 200 Intacto:**
   * Mantiene estricta la exigencia de $\ge 40$ barras continuas de la EMA 200 en el abismo opuesto de la Banda 3.5 para garantizar una tendencia macro totalmente madura e irreversible.
3. **Colchón de Stop Loss en 3 Ticks (v4.0 Default):**
   * El SL dinámico vivo de Ticket 1 se ubica a **3 ticks detrás de la Banda Media viva** (`keltnerBig.Midline[0] ± 3tk`), blindando los trades de retrocesos milimétricos y asegurando los cobros de $60 USD.
4. **Campaña por Relevos ($60 / $30 / $20) desde Banda Gatillo:**
   * **Ticket 1:** Despegue inicial con meta de **+$60.00 USD** ($600 ES = 48 ticks).
   * **Tickets 2 y 3:** Relevos con meta calibrada a **+$30.00 USD** cada uno ($300 ES = 24 ticks), exigiendo $\ge 30$ ticks desde la Banda Gatillo seleccionada y confirmación de TEMA 9.
   * **Ticket 4 en adelante:** Gotero de **+$20.00 USD** ($200 ES = 16 ticks), exigiendo **Peaje Caro de $\ge 35$ ticks** fuera y **SL Ceñido a +12 ticks adelante de Banda Gatillo** para blindar los $120 USD acumulados.
5. **Descanso Táctico en Relevos (3 Barras):**
   * Al cobrar el TP, el bot da un respiro de **3 barras** (`RelayCooldownBars = 3`) permitiendo que la absorción y rebotes contra la mecha sucedan fuera del mercado.
6. **Filtro de Inercia TEMA 9 en Relevos:**
   * Al concluir las 3 barras de descanso, el bot exige que la **TEMA 9 conserve la fuerza a favor** (`tema9[0] < tema9[1]` en short, `>` en long). Si el precio rebotó, TEMA 9 se dobla y el pase de posta se **aborta automáticamente**, protegiendo el botín ganado.
7. **Cuarentena en 0 Minutos:**
   * Desactivada por defecto (`QuarantineMinutes = 0`), gobernada sanamente por las 3 barras de enfriamiento estructurales de Ticket 1 para no enjaular la operativa en megatendencias.
8. **Pausa Táctica de Confirmación EMA 40b (T1):**
   * Si el precio ya venía flotando afuera antes de que la EMA 200 completara sus 40 barras en el abismo, **NO se dispara en la barra 40**. Espera que termine esa barra y evalúa en la siguiente barra (41+) para evitar entrar en trampas de rebote.
9. **Alerta de Fina Coquetería EMA 40b:**
   * Al alcanzar exactamente 40 barras continuas en abismo, emite sonido configurable (`Ding.wav`), dibuja flecha y texto en la gráfica, e imprime reporte destacado en el log.
10. **Stop Loss Escalonado Dinámico (Opción B para T2/T3):** Trailing vivo anclado a Banda Gatillo, con avances de +12tk (Stage 1 $\ge 35$tk) y +20tk (Stage 2 $\ge 40$tk).

---

## 2. Registro de Sesiones Evaluadas en Playback (MES)

| # | Fecha | Día | Tickets Disparados | PnL Neto Total | Tickets Ganados / Perdidos | Observaciones de la Campaña | Estado |
| :---: | :---: | :---: | :---: | :---: | :---: | :--- | :---: |
| **1** | 11/09/2026 | Lunes | 1 (T1) | **+$57.45 USD** | 1 Win / 0 Loss | Disparo T1 Long a 7502.50. Salida en TP Limit a 7514.00 (+48tk). Fin de campaña por espacio < 30tk. | Cobrado |
| **2** | 11/11/2026 | Miércoles | 1 (T1) | **+$57.45 USD** | 1 Win / 0 Loss | Disparo T1 Long a 7647.50. Salida en TP Limit a 7659.50 (+48tk). Fin de campaña por espacio < 30tk. | Cobrado |
| **3** | 11/12/2026 | Jueves | 1 (T1) | **+$57.45 USD** | 1 Win / 0 Loss | Disparo T1 Long a 7659.00. Salida en TP Limit a 7671.00 (+48tk). Relevo no disparó (espacio 21.4tk < 30tk). | Cobrado |
| **4** | 11/04/2026 | Miércoles | 1 (T1) | **+$58.70 USD** | 1 Win / 0 Loss | Disparo T1 Long a 7706.25. Salida en TP Limit a 7718.25 (+48tk). Relevo no disparó (espacio 20.7tk < 30tk). | Cobrado |
| **5** | 11/02/2026 | Lunes | 2 (T1 + T2) | **+$87.40 USD** | 2 Win / 0 Loss | ¡Relevo perfecto! T1 Long cobrado a 7688.50 (+48tk = +$58.70) y T2 Long cobrado a 7693.50 (+24tk = +$28.70). T3 frena por distancia 8.1tk < 30tk y activa Cuarentena de Saciedad. Cero sobreoperar. | Doble Cobro |
| **6** | 11/05/2026 | Jueves | 13 (11 T1, 2 T2) | **+$434.35 USD** | 10 Win / 3 Loss | **¡Jornada Histórica Récord!** 10 cobros en TP (100% efectividad en Relevos T2). El descanso de 3b y TEMA9 eliminaron todas las pérdidas en T3 y T2. Solo 3 SLs sanos de exploración en T1 (-$42.55, -$11.30, -$18.80) ceñidos por Banda Media. | Mega-Récord |
| **7** | 11/13/2026 | Viernes | 3 (T1, T1, T1) | **+$46.10 USD** | 2 Win / 1 Loss | Calibración con Colchón 3tk: T1 Short SL (-$22.55), T1 Short TP (+51.20) y T1 Short cobrado (+17.45) salvado por el tick extra en Banda Media. Día positivo. | Cobrado |
| **8** | 11/17/2026 | Martes | 4 (T1, T1, T2, T1) | **+$59.80 USD** | 2 Win / 2 Loss | Sesión del trade inicial histórico: T1 Short TP (+58.70), descarte quirúrgico de T2 por TEMA9 alcista, nuevo despegue T1 Short TP (+61.20), T2 Short en SL (-$33.80) y T1 Short en SL (-$26.30). Día positivo. | Ganador |

---

## 3. Resumen Acumulado de Métricas (8 Sesiones en Playback)
* **Sesiones / Días Evaluados:** 8 de 8 Ganadores (**100% Win Rate de Días**)
* **Trades Totales Ejecutados:** 26 trades
* **Trades Ganados:** 20 (**76.9% Win Rate**)
* **Trades Perdidos:** 6 (23.1% - micro-stops controlados en Banda Media)
* **PnL Neto Acumulado en el Bolsillo:** **+$858.70 USD** (¡En ES serían **+$8,587.00 USD**!)
* **Profit Factor Global:** **5.45** ($1,051.75 USD brutos ganados / $193.05 USD en pérdidas)
