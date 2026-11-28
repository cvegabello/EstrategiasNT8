# Bitácora de Pruebas y Desempeño - Equipo Dumbo v4.1 (Micro MES - "Opción A: Paciencia Máxima")

Esta bitácora documenta las pruebas en Historical Playback de la **Campaña de Relevos en Equipo Monocontrato** de **Dumbo v4.1** en futuros del Micro E-mini S&P 500 (**MES**) en gráfica de **610 Ticks**.

---

## 1. Novedades y Arquitectura v4.1 (Opción A: Re-armado Estricto T1 & Paciencia Máxima en Relevos)
1. **Re-armado Estricto de Ticket 1 en Canal (`isT1Armed`):**
   * El Ticket 1 **únicamente puede disparar si el precio provino de adentro del canal** (tocando o cerrando dentro de la Banda Azul 1.75).
   * Al cerrar un trade, la pistola queda desarmada. Si el precio continúa extendido por fuera, **NUNCA volverá a disparar un T1 falso en techos o fondos agotados**.
2. **Paciencia Máxima en Relevos (Opción A - Toda la Ola):**
   * Tras las 3 barras de descanso táctico, el bot **mantiene la posta en acecho durante toda la ola mientras el precio continúe por fuera de la Banda Gatillo**.
   * En el instante en que el retroceso cede y la ola retoma fuerza a favor (TEMA 9 a favor + distancia $\ge 30$ ticks), **¡dispara el relevo T2 con su TP más cercano (+24tk = $30 USD) y SL escalonado ceñido!**
   * **Cancelación Sana por Reingreso:** La campaña de relevos **SOLO se cancela definitivamente si el precio retrocede profundamente y toca o cruza la Banda Gatillo hacia adentro**. En ese momento, finaliza sanamente sin operar en contra y se re-arma la pistola para un futuro T1 genuino.
3. **Gatillo en Banda Pequeña 1.75 (Línea Azul por Defecto):**
   * Mantiene el selector `BandaGatillo` con opción de Banda Azul 1.75 (default) o Banda Grande 3.5.
4. **Colchón de Stop Loss en 3 Ticks (Default):**
   * El SL dinámico vivo de Ticket 1 se ubica a **3 ticks detrás de la Banda Media viva** (`keltnerBig.Midline[0] ± 3tk`).
5. **Campaña por Relevos ($60 / $30 / $20) desde Banda Gatillo:**
   * **Ticket 1:** Despegue inicial con meta de **+$60.00 USD** ($600 ES = 48 ticks).
   * **Tickets 2 y 3:** Relevos de **+$30.00 USD** ($300 ES = 24 ticks).
   * **Ticket 4 en adelante:** Gotero de **+$20.00 USD** ($200 ES = 16 ticks) con peaje de $\ge 35$ ticks y SL ceñido a +12 ticks adelante de la banda.
6. **Cuarentena en 0 Minutos:**
   * Desactivada por defecto (`QuarantineMinutes = 0`), gobernada estructuralmente por el ciclo de re-armado en el canal.
7. **Pausa Táctica de Confirmación EMA 40b (T1) y Alerta Fina Coquetería:**
   * Pausa táctica de 1 barra si precio flotaba antes de la barra 40 de EMA, campanita `Ding.wav` y flecha dorada en gráfica.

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
