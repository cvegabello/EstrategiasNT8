# Ficha Técnica - Equipo Dumbo v5.3 (Micro MES & ES - "SL Adaptativo en T1 por Pendiente")

Esta versión introduce la **calibración adaptativa del Stop Loss para Ticket 1**, resolviendo el problema de arriesgar demasiados ticks en mercados con baja inclinación direccional.

---

## 1. Problema Identificado
* Cuando se dispara un Ticket 1 y la **Línea Blanca (Banda Media 52 EMA)** está prácticamente plana o con pendiente cercana a cero (compresión/consolidación):
  * Colocar el Stop Loss detrás de la Línea Blanca arriesgaba innecesariamente 30 a 40 ticks si el breakout fallaba rápidamente.
* En cambio, si la Línea Blanca tiene una pendiente fuerte y pronunciada, la tendencia macro está confirmada y el respiro detrás de la Línea Blanca es óptimo.

---

## 2. La Solución Técnica v5.3: "Stop Loss Adaptativo en T1"

### A. Medición Dinámica de la Pendiente de la Línea Blanca:
* Al momento del disparo de Ticket 1:
  * Para Long: $\text{slope} = (\text{Midline}[0] - \text{Midline}[\text{Lookback}]) / \text{TickSize}$
  * Para Short: $\text{slope} = (\text{Midline}[\text{Lookback}] - \text{Midline}[0]) / \text{TickSize}$

### B. Decisión del Nivel de Stop Loss:
* **Si la Pendiente es Débil / Plana ($\text{slope} < \text{Umbral}$):**
  * El Stop Loss se coloca **ceñido detrás de la Línea Azul** (Banda 1.75 Gatillo $\pm$ colchón, por defecto 1 tick).
  * Reduce el riesgo del trade dramáticamente (de ~35 ticks a solo ~12-16 ticks).
  * Durante la vida del trade, el Trailing Stop acompaña a la **Línea Azul**.
* **Si la Pendiente es Fuerte ($\text{slope} \ge \text{Umbral}$):**
  * El Stop Loss se coloca en su nivel clásico **detrás de la Línea Blanca** (Banda Media $\pm$ 3 ticks).
  * Durante la vida del trade, acompaña a la **Línea Blanca**.

---

## 3. Nuevos Parámetros Configurables en NinjaTrader 8 (v5.3)

* **Versión:** `v5.3`
* **Grupo "08. Opción B: Salto Escalonado de Stop Loss":**
  * `Lookback Pendiente Línea Blanca (Barras)`: **3 barras**
  * `Umbral Pendiente Línea Blanca (Ticks)`: **2.0 ticks**
  * `Colchón SL Línea Azul T1 Plano (Ticks)`: **1 tick**
