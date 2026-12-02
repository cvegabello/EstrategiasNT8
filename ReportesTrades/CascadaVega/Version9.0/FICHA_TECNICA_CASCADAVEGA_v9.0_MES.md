# Ficha Técnica - CascadaVega ES/MES v9.0 ("Escudo de Capital Progresivo: 1 / 2 / 3 Contratos")

La **Versión 9.0** de [Tick610_CascadaVegaES.cs](file:///c:/Users/carlo/Documents/NinjaTrader 8/bin/Custom/Strategies/Tick610/Tick610_CascadaVegaES.cs) rediseña la gestión de contratos y la protección del Stop Loss tras analizar las pérdidas del 30 de Noviembre (`-$112.65`) y 1 de Diciembre (`-$48.90`), permitiendo arrancar en vivo con mínimo riesgo e ir escalando progresivamente.

---

## 1. Selector de Contratos (`Contracts = 1` por defecto)

* **Modo `1` Contrato ("El Cajero Solitario" — Defecto v9.0):**
  * Entra con `1` contrato y coloca una orden **TP Limit real** de **El Cajero** (`RatchetCajeroTargetTicks = 18` ticks = `+$22.50 USD` brutos en MES / `+$225` en ES).
  * No intenta liquidar por Banda 3.5; su única misión es cobrar rápido como Cajero, protegido por Stop Real, Aborto en Cuna, Swing Prematuro, Asfixia y Pisos/Techos de Cemento.
* **Modo `2` Contratos ("Cajero + Banda 3.5" — Fase Intermedia):**
  * **C1:** Sale con TP Limit de El Cajero (`+18` ticks).
  * **C2:** Corre protegido por Pisos/Techos de Cemento y liquida al tocar la **Banda Externa 3.5** (`Exit_Ratchet_C2_Upper35` / `Lower35`).
* **Modo `3` Contratos ("Escuadrón Completo"):**
  * **C1:** Sale vía **Tranca Universal de Adamantium**.
  * **C2:** Liquida en **Banda Externa 3.5**.
  * **C3:** Corre en órbita con Pisos de Cemento y **Modo Ahogo Chicle `4tk`**.

---

## 2. Break-Even Global con Colchón (`RatchetGlobalBeEnabled = true`)

Resuelve el dilema entre perder después de haber cobrado C1 (`-$48.90` el 1 de Dic) vs ahogar buenas corridas con Break-Even estricto de `+1 tick`:
* Apenas cobra **C1 (El Cajero)** (tanto en Modo 2 vía Limit como en Modo 3 vía Tranca):
  * Calcula cuántos ticks de respiro detrás de `entryPrice` mantienen el balance **global completo del trade** en $\ge \approx \$0$ netos (descontando `RatchetBeCommissionBufferTicks = 3` ticks de comisiones y topado a `RatchetBeMaxCushionTicks = 10` ticks).
  * *Ejemplo Modo 2 (`+18tk` en C1, queda 1 contrato):* C2 gana hasta **`10 ticks`** de colchón detrás de la entrada $\rightarrow$ nunca cierra en rojo si falla, pero aguanta retests normales.
  * *Ejemplo Modo 3 (`+15tk` en C1, quedan 2 contratos):* C2+C3 obtienen **`6 ticks`** de colchón detrás de la entrada $\rightarrow$ si se devuelve, el neto global cierra en `~$0` o positivo en lugar de perder `-$48.90`.

---

## 3. Orden Stop Loss Física Real en Broker (`RatchetUseBrokerStopOrder = true`)

* Desde el instante de entrada (`ExecuteAceEntry`) y al activarse el Break-Even Global, coloca/actualiza una orden real **`SetStopLoss`** en el broker.
* Evita deslizamientos intra-vela en cierres `OnBarClose` como ocurrió el 30 de Noviembre (`SL 7345.00` deslizado hasta cierre `7343.00` = `-$112.65`).

---

## 4. Calibración Filtro Pendiente EMA 200 (`0.04`)

* `RatchetEmaMinSlopeThreshold` pasa de `0.025` a **`0.04`**, bloqueando entradas en mercados laterales casi planos (como el 30 Nov `+0.0266` y 1 Dic `-0.0258`).
