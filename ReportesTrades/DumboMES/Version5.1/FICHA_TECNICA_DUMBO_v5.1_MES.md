# Ficha Técnica - Equipo Dumbo v5.1 (Micro MES & ES - "Micro-Escudo Trailing")

Esta versión introduce la **calibración asimétrica del Stop Loss para Relevos de Fase Profunda (T4 en adelante)**, resolviendo definitivamente el problema del "Elástico Roto" observado en las megatendencias.

---

## 1. Problema Identificado en v5.0 (Trade 11 del 19 de Noviembre)
* En megatendencias rápidas, el precio se desploma o dispara verticalmente alcanzando distancias de **+70 a +90 ticks** de la Banda Azul 1.75.
* En **T4, T5, T6, T7+**, el Take Profit busca una meta corta de **+$20 USD (+16 ticks)**.
* Sin embargo, al tener el Stop Loss anclado a la Banda Azul, cuando la ola se agota en el fondo, el SL quedaba a más de 40-60 ticks de distancia, provocando pérdidas de **-$52 a -$58 USD** en un solo trade.
* Esto invertía el ratio beneficio/riesgo a casi **3 a 1 en contra** en las profundidades de la ola.

---

## 2. La Solución Técnica v5.1: "Micro-Escudo Trailing Configurable"
1. **Etapas Tempranas 100% Intactas (Cero Asfixia):**
   * **Ticket 1:** Trailing amplio en Banda Media (52 EMA) $\pm 3$ ticks de colchón.
   * **Tickets 2 y 3:** Respiro estructural amplio anclado en la **Banda Azul (1.75 Dev)** con 1 tick de holgura.
2. **Relevos T4 en Adelante (Scalping Asimétrico 2 a 1):**
   * **Parámetro Expuesto en la UI:** `Ticket4PlusTrailingSlDollars` (por defecto **$10.0 USD** en MES / auto-escala a **$100.0 USD** en ES).
   * **Distancia en Ticks:** 8 ticks (2.00 puntos).
   * **Mecánica:**
     * Al entrar (Long o Short), el SL inicial se coloca a exactamente **8 ticks ($10 USD)** de la entrada.
     * Si el precio avanza a favor de la posición, el SL actúa como un **Trailing Stop estricto persiguiendo al extremo de la barra (High[0] - 8tk para Long / Low[0] + 8tk para Short)**.
     * **NUNCA retrocede:** Solo avanza a favor del trade. Si el precio avanza 2 puntos, queda en Breakeven; si avanza más, asegura ganancias.
     * Si la ola se agota de inmediato, la pérdida máxima es de **-$10 USD** (en vez de -$58 USD).

---

## 3. Parámetros Clave en NinjaTrader 8
* **Nombre de Estrategia:** `Tick610_DumboES`
* **Versión:** `v5.1`
* **Grupo "08. Opción B: Salto Escalonado de Stop Loss":**
  * `T4+ Trailing SL Escudo ($ USD)`: **10.0** (Configurable entre 2.0 y 100.0 USD).
