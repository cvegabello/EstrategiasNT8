# Ficha Técnica - Equipo Dumbo v5.31 (Micro MES & ES - "Distancia Mínima EMA 200 >= 10 Ticks a Banda 3.5 en T1")

Esta versión agrega un **segundo blindaje estructural para Ticket 1**, evitando disparar entradas iniciales cuando la **EMA 200** está demasiado pegada a la banda externa del Canal Grande (`3.5 ATR`).

---

## 1. Problema Identificado
* Aunque la EMA 200 llevara 40+ barras en el abismo por fuera del Canal Grande (`3.5 ATR`), si al momento exacto de disparar **Ticket 1** la EMA 200 ya se encontraba casi tocando la banda exterior ($\text{distancia} < 10 \text{ ticks}$), el contexto macro perdía separación real y aumentaba el riesgo de un cruce o atrapamiento inmediato.

---

## 2. La Solución Técnica v5.31: "Colchón Macro EMA 200 (>= 10 Ticks) en T1"

* **Alcance estricto:** Aplica únicamente al disparar **Ticket 1** en [EvaluarEntradasTicket1](file:///c:/Users/carlo/Documents/NinjaTrader 8/bin/Custom/Strategies/Tick610/Tick610_DumboES.cs) (no interrumpe el conteo histórico de las 40 barras en el abismo ni bloquea los Relevos T2+).
* **Fórmula de separación:**
  * **LONG:** $\text{dist} = (\text{KeltnerBig.Lower}[0] - \text{EMA200}[0]) / \text{TickSize} \ge 10.0 \text{ ticks}$
  * **SHORT:** $\text{dist} = (\text{EMA200}[0] - \text{KeltnerBig.Upper}[0]) / \text{TickSize} \ge 10.0 \text{ ticks}$
* Si en la barra de disparo la distancia es menor a `10` ticks, se registra en la Output Window (`BLOQUEO EMA200 T1`) y la entrada queda bloqueada.

---

## 3. Nuevo Parámetro Configurable en NinjaTrader 8 (v5.31)

* **Versión:** `v5.31`
* **Grupo "05. Filtro Macro EMA 200":**
  * `Distancia Mínima EMA 200 a Banda 3.5 (Ticks)`: **`10`** ticks por defecto (rango `0.0` a `100.0`).
