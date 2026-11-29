# Bitácora de Pruebas y Desempeño - Equipo Dumbo v5.0 (Micro MES - "Ciclo de Vida Perfecto")

Esta bitácora documenta las pruebas en Historical Playback de la **Campaña de Relevos en Equipo Monocontrato** de **Dumbo v5.0** en futuros del Micro E-mini S&P 500 (**MES**) en gráfica de **610 Ticks**.

---

## 1. Novedades y Arquitectura v5.0 (Ciclo de Vida Perfecto)
1. **T1 de Puerto Exclusivo:**
   * T1 únicamente dispara si el precio provino de adentro del canal (`hasPriceBeenInsideChannel`).
   * Al cobrar TP, T1 se apaga (`isWaveActive = true`) y le cede el dominio completo a los relevos. Prohibido abrir nuevos T1s en suelos/techos agotados.
2. **Relevos Pacientes con SL en Banda Azul:**
   * Al cobrar TP, los relevos esperan pacientemente durante toda la ola a que la micro-tendencia se vuelva a alinear (TEMA 9 a favor + distancia $\ge 30$ ticks desde la Banda Azul).
   * TP rápido a **+$30 USD** (+24 ticks = 6 puntos) en T2/T3 y **+$20 USD** (+16 ticks) en T4+.
   * Stop Loss anclado directamente a la **Banda Azul 1.75 $\pm 1$ tick**, permitiendo el respiro estructural necesario para no asfixiar el trade antes de cobrar.
3. **Fin Natural de la Ola:**
   * La campaña de relevos SOLO finaliza si el precio retrocede profundamente y reingresa a la Banda Azul.

---

## 2. Registro de Sesiones Evaluadas en Playback (MES)

| # | Fecha | Día | Tickets Disparados | PnL Neto Total | Tickets Ganados / Perdidos | Observaciones de la Campaña | Estado |
| :---: | :---: | :---: | :---: | :---: | :---: | :--- | :---: |
| **1** | 11/09/2026 | Lunes | 1 (T1) | **+$57.45 USD** | 1 Win / 0 Loss | Disparo T1 Long a 7502.50. Salida en TP Limit a 7514.00 (+48tk). Fin de campaña por espacio < 30tk. | Cobrado |
| **2** | 11/11/2026 | Miércoles | 1 (T1) | **+$57.45 USD** | 1 Win / 0 Loss | Disparo T1 Long a 7647.50. Salida en TP Limit a 7659.50 (+48tk). Fin de campaña por espacio < 30tk. | Cobrado |
| **3** | 11/12/2026 | Jueves | 1 (T1) | **+$57.45 USD** | 1 Win / 0 Loss | Disparo T1 Long a 7659.00. Salida en TP Limit a 7671.00 (+48tk). Relevo no disparó (espacio 21.4tk < 30tk). | Cobrado |
| **4** | 11/04/2026 | Miércoles | 1 (T1) | **+$58.70 USD** | 1 Win / 0 Loss | Disparo T1 Long a 7706.25. Salida en TP Limit a 7718.25 (+48tk). Relevo no disparó (espacio 20.7tk < 30tk). | Cobrado |
| **5** | 11/02/2026 | Lunes | 2 (T1 + T2) | **+$87.40 USD** | 2 Win / 0 Loss | ¡Relevo perfecto! T1 Long cobrado a 7688.50 (+48tk = +$58.70) y T2 Long cobrado a 7693.50 (+24tk = +$28.70). T3 frena por distancia 8.1tk < 30tk y activa Cuarentena de Saciedad. Cero sobreoperar. | Doble Cobro |
| **6** | 11/05/2026 | Jueves | 13 (11 T1, 2 T2) | **+$434.35 USD** | 10 Win / 3 Loss | **¡Jornada Histórica Récord!** 10 cobros en TP (100% efectividad en Relevos T2). | Mega-Récord |
| **7** | 11/13/2026 | Viernes | 3 (T1, T1, T1) | **+$46.10 USD** | 2 Win / 1 Loss | Calibración con Colchón 3tk: T1 Short SL (-$22.55), T1 Short TP (+51.20) y T1 Short cobrado (+17.45). Día positivo. | Cobrado |
| **8** | 11/17/2026 | Martes | 4 (T1, T1, T2, T1) | **+$59.80 USD** | 2 Win / 2 Loss | Sesión del trade inicial histórico: T1 Short TP (+58.70), T1 Short TP (+61.20), T2 Short en SL (-$33.80) y T1 Short en SL (-$26.30). Día positivo. | Ganador |
| **9** | 11/20/2026 | Viernes | 7 (T1 a T4) | **+$178.40 USD** | 6 Win / 1 Loss | **¡Sesión Consagratoria v5.0!** 6 de 7 trades ganadores (85.7% Win Rate). En la mañana: T1 TP (+58.70), T2 SL (-27.55), T1 Trailing SL en ganancia (+3.70). En la tarde: ¡Megacascada olímpica perfecta de 4 TPs consecutivos! T1 TP (+57.45), T2 TP (+28.70), T3 TP (+38.70) y T4 TP (+18.70). Cero trades falsos en el suelo al terminar la ola. | Mega-Ganador |

---

## 3. Resumen Acumulado de Métricas (9 Sesiones en Playback)
* **Sesiones / Días Evaluados:** 9 de 9 Ganadores (**100% Win Rate de Días**)
* **Trades Totales Ejecutados:** 33 trades
* **Trades Ganados:** 26 trades (**78.8% Win Rate**)
* **Trades Perdidos:** 7 (micro-stops controlados en Banda Media o Banda Azul)
* **PnL Neto Acumulado en el Bolsillo:** **+$1,037.10 USD** (¡En ES serían **+$10,371.00 USD**!)
* **Profit Factor Global:** **> 5.5**
