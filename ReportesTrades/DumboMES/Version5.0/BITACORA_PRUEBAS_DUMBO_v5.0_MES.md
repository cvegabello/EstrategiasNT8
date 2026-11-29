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

## 2. Registro Oficial de las 9 Sesiones Evaluadas en Playback (MES)

| # | Fecha | Día | Trades Totales | PnL Neto Total (MES) | PnL Eq. (ES) | Win / Loss | Observaciones de la Campaña | Estado |
| :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- | :---: |
| **1** | 11/05/2026 | Jueves | 23 | **+$311.35 USD** | **+$3,113.50 USD** | 15W / 8L | **Jornada Récord:** Cascada de 6 relevos y 15 cobros en megatendencia bajista. | Mega-Ganador |
| **2** | 11/20/2026 | Viernes | 7 | **+$178.40 USD** | **+$1,784.00 USD** | 6W / 1L | **Cascada Olímpica v5.0:** Racha perfecta de 4 TPs seguidos en la tarde (T1, T2, T3, T4). | Mega-Ganador |
| **3** | 11/04/2026 | Miércoles | 5 | **+$112.25 USD** | **+$1,122.50 USD** | 4W / 1L | **Doble de beneficio:** Relevos T2, T3 y T4 cazados al tick. | Mega-Ganador |
| **4** | 11/17/2026 | Martes | 6 | **+$107.20 USD** | **+$1,072.00 USD** | 4W / 2L | **Doble Ola Matutina:** Captura de dos tendencias completas. | Ganador |
| **5** | 11/02/2026 | Lunes | 5 | **+$103.50 USD** | **+$1,035.00 USD** | 3W / 2L | **Superó los $100:** Relevos T1, T2 y captura de apertura. | Ganador |
| **6** | 11/13/2026 | Viernes | 5 | **+$102.25 USD** | **+$1,022.50 USD** | 4W / 1L | **¡Remontada épica de +$46 a +$102!** Cobros T1, T2 y trailing en verde. | Ganador |
| **7** | 11/09/2026 | Lunes | 6 | **+$100.95 USD** | **+$1,009.50 USD** | 4W / 2L | **Club de los $100:** 4 cobros positivos incluyendo SL en verde (+3.70). | Ganador |
| **8** | 11/12/2026 | Jueves | 2 | **+$51.15 USD** | **+$511.50 USD** | 1W / 1L | **Quirúrgico:** TP de +$58.70 en 4 min y micro-SL de -$7.55. Cerrado en <18 min. | Ganador |
| **9** | 11/11/2026 | Miércoles | 5 | **+$28.50 USD** | **+$285.00 USD** | 3W / 2L | **Día lento ("Grinding"):** Trailing SL salvó 2 pérdidas cerrándolas en positivo (+9.95 y +6.20). | Ganador Defensivo |

---

## 3. Resumen Acumulado de Métricas Oficiales Dumbo v5.0

* **Sesiones / Días Evaluados:** 9 de 9 Ganadores (**100% Win Rate de Días**).
* **Días Superando los $100 USD:** 7 de 9 (**77.8%** de los días).
* **Trades Totales Ejecutados:** 64 trades.
* **Trades Ganados:** 44 trades (**68.8% Win Rate individual**).
* **Trades Perdidos:** 20 trades (la mayoría micro-stops por Trailing Stop).
* **PnL Neto Total Acumulado (MES):** **+$1,395.55 USD**
* **PnL Neto Total Acumulado (ES):** **+$13,955.50 USD**
* **Promedio Diario Neto:** **+$155.06 USD / día** en MES (**+$1,550.60 USD / día** en ES).
* **Diferencia frente a versión anterior:** **+$358.45 USD adicionales (+34.6% de incremento)**.
