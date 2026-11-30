# Ficha Técnica - Equipo Dumbo v5.3 (Micro MES & ES - "SL Adaptativo en T1 por Pendiente Normalizada")

Esta versión introduce la **calibración adaptativa del Stop Loss para Ticket 1**, utilizando el cálculo de **Pendiente Normalizada Institucional (Regresión Lineal OLS 5 barras / ATR 14)** idéntico al motor de [Tick610_CascadaVegaES.cs](file:///c:/Users/carlo/Documents/NinjaTrader 8/bin/Custom/Strategies/Tick610/Tick610_CascadaVegaES.cs) y al indicador visor [PAS_PendienteNormalizada.cs](file:///c:/Users/carlo/Documents/NinjaTrader 8/bin/Custom/Indicators/PAS_PendienteNormalizada.cs).

---

## 1. Problema Identificado
* Cuando se dispara un Ticket 1 y la **Línea Blanca (Banda Media 52 EMA)** está prácticamente plana o con pendiente débil (ratio adimensional cercano a cero por compresión o consolidación):
  * Colocar el Stop Loss detrás de la Línea Blanca arriesgaba innecesariamente 30 a 40 ticks si el breakout fallaba rápidamente.
* En cambio, si la Línea Blanca tiene una aceleración institucional confirmada ($\ge 0.16$), la tendencia macro tiene inercia y el respiro amplio detrás de la Línea Blanca es óptimo para no salir prematuramente por ruido.

---

## 2. La Solución Técnica v5.3: "Stop Loss Adaptativo en T1"

### A. Algoritmo Institucional de Pendiente Normalizada:
Al momento exacto del disparo de Ticket 1:
1. **Regresión Lineal OLS de 5 barras centradas sobre la Banda Media:**
   $$\text{linRegSlope} = \frac{2 \cdot \text{Midline}[0] + 1 \cdot \text{Midline}[1] - 1 \cdot \text{Midline}[3] - 2 \cdot \text{Midline}[4]}{10.0}$$

2. **Normalización Adimensional por Volatilidad ATR(14):**
   $$\text{normSlope} = \frac{\text{linRegSlope}}{\text{ATR}(14)[0]}$$

### B. Decisión del Nivel de Stop Loss:
* **Para Entradas LONG:**
  * Si $\text{normSlope} < 0.16$ (Pendiente débil / plana):
    * SL ceñido **detrás de la Línea Azul** ($\text{Banda 1.75 Gatillo} - 1 \text{ tick}$).
    * Durante el trade, persigue dinámicamente a la Línea Azul.
  * Si $\text{normSlope} \ge 0.16$ (Aceleración alcista fuerte):
    * SL clásico **detrás de la Línea Blanca** ($\text{Banda Media} - 3 \text{ ticks}$).
    * Durante el trade, persigue dinámicamente a la Línea Blanca.

* **Para Entradas SHORT:**
  * Si $\text{normSlope} > -0.16$ (Pendiente débil / plana):
    * SL ceñido **detrás de la Línea Azul** ($\text{Banda 1.75 Gatillo} + 1 \text{ tick}$).
    * Durante el trade, persigue dinámicamente a la Línea Azul.
  * Si $\text{normSlope} \le -0.16$ (Aceleración bajista fuerte):
    * SL clásico **detrás de la Línea Blanca** ($\text{Banda Media} + 3 \text{ ticks}$).
    * Durante el trade, persigue dinámicamente a la Línea Blanca.

---

## 3. Nuevos Parámetros Configurables en NinjaTrader 8 (v5.3)

* **Versión:** `v5.3`
* **Grupo "08. Opción B: Salto Escalonado de Stop Loss":**
  * `Umbral Pendiente Normalizada Línea Blanca (Ratio)`: **0.16** (Idéntico al estándar de Cascada y visor PAS)
  * `Colchón SL Línea Azul T1 Plano (Ticks)`: **1 tick**
  * `Colchón Respiro SL Banda Media T1 (Ticks)`: **3 ticks**
