# Backlog Maestro de Bugs y Mejoras (Post-Muestreo)

> **Regla de Disciplina Estadística (Activa):**  
> **NO** modificar reglas de entrada, salida ni filtros en `Tick610_DumboES v5.4` ni en `Tick610_CascadaVegaES v9.0` mientras dure el muestreo Playback (Sep–Dic 2026).  
> - **Carlos (TradingJournalWeb):** Etiqueta los trades en el Journal con los `#tags` correspondientes cuando aparezcan.  
> - **Antigravity (Este documento):** Registra aquí cada bug técnico, ubicación en código, evidencia por fecha y candidato de prueba **A/B** para implementar de forma ordenada en **`Dumbo v5.5`**, **`CascadaVega v9.1`** y **`TradingJournalWeb`**.

---

## 1. `Tick610_DumboES` (`v5.4` → futura `v5.5`)

### BUG-D1 — Trailing SL positivo clasificado falsamente como TP (`#bug-sl-falso-tp`)
- **Severidad:** Alta (silencioso hoy, peligroso si se agrega BE/Trailing sobre Banda 1.75).
- **Código exacto:** [`Tick610_DumboES.cs#L391`](../Strategies/Tick610/Tick610_DumboES.cs#L391) dentro de [`VerificarCierreDeTrades()`](../Strategies/Tick610/Tick610_DumboES.cs#L381-L447):
  ```csharp
  bool isTp = exitName.IndexOf("TP", StringComparison.OrdinalIgnoreCase) >= 0 || pnl > 0;
  ```
- **Qué ocurre:** Cuando `Dumbo_Long_T1` (o `Short`) dura suficientes barras como para que la Midline supere el precio de entrada y luego toca `Exit_Dumbo_SL_T1` en ganancia (`pnl > 0`), `exitName` **no** contiene `"TP"`, pero `|| pnl > 0` fuerza `isTp = true`.
- **Consecuencias:**
  1. Imprime un log falso de `¡PUM, COBRADO TICKET 1! POSTA EN MANO: Relevo T2 acechando pacientemente`.
  2. Activa `waitingForNextRelay = true` e `isWaveActive = true` tras un Stop Loss (y si `QuarantineMinutes > 0`, dispara cuarentena de fin de campaña al evaluar `enteredChannel` en `EvaluarSiguienteRelevo()`, cuando la regla de SL en `T1` dice no entrar en cuarentena).
  3. **Riesgo futuro en `v5.5`:** Si implementamos BE / trailing de ganancia en `T1` por encima de `Banda 1.75`, un SL en ganancia seguiría fuera del canal y **dispararía un `T2` falso** después de haber sido sacado por SL.
- **Evidencia observada:** `2026-12-17` trades `#8` (`11:41:17`, `Exit_Dumbo_SL_T1` `+$7.45`) y `#9` (`13:00:12`, `Exit_Dumbo_SL_T1` `+$2.45`), `2026-11-06` trade `#3` (`09:51:05`, `Exit_Dumbo_SL_T1` `+$8.70`), `2026-11-09` trade `#4` (`09:51:10`, `+$3.70`), `2026-11-11` (`12:28:59` `+$9.95` y `13:22:09` `+$6.20`), `2026-11-13` (`10:18:19`, `+$12.45`), y `2026-11-20` (`11:45:04`, `+$9.95`). En los casos de `12/17` el `T2` fue cancelado por `enteredChannel = true` porque el SL en Midline ya estaba dentro de la Banda `1.75`.
- **Corrección propuesta (`v5.5`):** Quitar `|| pnl > 0` y evaluar únicamente `exitName.IndexOf("TP", StringComparison.OrdinalIgnoreCase) >= 0`.

### BUG-D2 — Contador de "Puerto" activo antes de las `09:35:00` (`#bug-puerto`)
- **Código exacto:** [`Tick610_DumboES.cs#L308`](../Strategies/Tick610/Tick610_DumboES.cs#L308) y [`UpdateMarketCounters()`](../Strategies/Tick610/Tick610_DumboES.cs#L888-L955).
- **Qué ocurre:** `UpdateMarketCounters()` se ejecuta antes de validar `currentTime < StartTime`, por lo que `hasPriceBeenInsideChannel` (y los contadores de barras flotantes) pueden cargarse con velas del pre-market y disparar un `T1` inmediato al abrir las `09:35:00`.
- **Evidencia observada:** `2026-10-07` y `2026-10-30` (`+99.3tk`, `-$37.55`).
- **Corrección propuesta (`v5.5`):** Resetear / congelar `hasPriceBeenInsideChannel` y contadores de flotación fuera de ventana RTH (`currentTime < StartTime || currentTime >= ForceCloseTime`). *(Nota: confirmar en A/B si el conteo `EMA200` en abismo de 40 barras sí debe seguir alimentándose del pre-market).*

### MEJORA-D1 — Gestión dinámica en `T1` tras MFE alto o día `>= +$100 USD` (`#mfe-alto-t1-plus100`)
- **Contexto / Idea de Carlos (`2026-12-17`):** En jornadas donde el día ya va con acumulado positivo fuerte (`>= +$100 USD`) y `T1` alcanza un MFE alto (`+$42.50` / `34tk` o `+$52.50` / `42tk`) sin llegar a los `48tk` de TP, se termina devolviendo casi toda la ganancia al SL de la Midline.
- **Evidencia observada:**
  - `2026-12-17` trades `#8` (`MFE $52.50 -> +$7.45`) y `#9` (`MFE $42.50 -> +$2.45`).
  - `2026-11-06` trade `#3` (`09:51:05`, `MFE $52.50 -> +$8.70`, `ETD $43.80`) con acumulado previo de apenas `+$41.15` (demuestra que condicionar a `>= +$100` diarios habría dejado por fuera este caso).
  - `2026-11-11` (`12:28:59`, `MFE $45.00 / +36tk -> +$9.95`) con día previo prácticamente plano.
  - `2026-11-13` (`10:18:19`, `MFE $53.75 / +43tk -> +$12.45`) y, en Cascada (`10:02:43`), `MFE $38.75 / +31tk -> -$5.05`.
  - `2026-11-20` (`11:45:04`, `MFE $51.25 / +41tk -> +$9.95`) con día previo en `+$31.15`.
  - `2026-11-23` (`10:24:57`, `MFE $53.75 / +43tk -> -$18.80`) siendo el 1er trade del día tras pausa de apertura (`10:01 AM`): demuestra otro caso donde `MEJORA-D1` habría pasado de pérdida a BE/positivo.
- **Hipótesis para A/B Test (`v5.5`):**
  - *Variante A:* Reducir `Ticket1Tp` de `48tk` (`$60`) a `40tk` (`$50`) cuando el PnL diario supere `+$100 USD`.
  - *Variante B (Candado / BE+ escalonado por MFE, independiente del PnL diario):* Sin recortar el TP de `48tk`, si `T1` alcanza `MFE >= +32tk` (`$40`) sube SL protector (ej. `+12/+16tk`), y si cruza `MFE >= +40tk` (`$50`) ajusta SL más cerca (ej. `+20/+24tk`). *(Requiere BUG-D1 corregido primero).*

### MEJORA-D2 — Tope / Escala del SL en Relevos `T2` y `T3` (`#relevo-sl-ancho`)
- **Código exacto:** [`EjecutarRelevo()`](../Strategies/Tick610/Tick610_DumboES.cs#L546-L569).
- **Qué ocurre:** En `T2` y `T3` el SL se ancla en `Banda Azul 1.75 +/- 1tk` buscando un TP fijo de `24tk` (`$30 USD`), pero cuando el precio está muy despegado del canal el riesgo real puede superar `50+ ticks` (`-$60` a `-$68 USD`).
- **Evidencia observada:** `2026-12-10` (`-$68.80`) y `2026-12-14` (`-$60.05`).
- **Hipótesis para A/B Test (`v5.5`):** Evaluar tope máximo específico para SL de relevos `T2/T3` (ej. `32–40tk`) o filtro de distancia máxima permitida vs TP de `24tk`.

### MEJORA-D3 — `T1` sobreextendido y umbral `MinBarsEmaOpposite = 40` (`#t1-sobreextendido`)
- **Código exacto:** [`MinBarsEmaOpposite = 40`](../Strategies/Tick610/Tick610_DumboES.cs#L178) y [`EvaluarEntradasTicket1()`](../Strategies/Tick610/Tick610_DumboES.cs#L622-L690).
- **Tensión detectada en la muestra:**
  - *Riesgo:* Algunas entradas `T1` muy tardías/extendidas fallaron (`2026-10-27` `-$23.80` a `+29.5tk`, `2026-12-14` `-$47.55` a `+54.2tk`, y `2026-11-19 09:49 AM` `Dumbo_Long_T1 @ 7428.25 -> 7419.25` comprando a `+40+tk` sobre `Banda 1.75` contra doble techo tras haber fallado un `T1` previo).
  - *Beneficio a proteger:* La megacampaña del `2026-11-05` nació con un `T1` a `+63.2tk` (`+$54.95`) que encadenó relevos `T1..T7` (`+$462.65` ese día), y en **`2026-11-25` (`12:10:23`)** otro `T1` a **`+69.1tk`** (`slRiskTicks: 80`, `MAE $78.75` sostenido al límite por la Midline) cobró **`+$56.20`** y habilitó relevo `T2` (`+$24.95`).
- **Hipótesis para A/B Test (`v5.5`):** Probar `MinBarsEmaOpposite` (`40` vs `15–20` barras) y/o `MaxSeparationT1` midiendo el impacto neto sin sacrificar días tendenciales tipo `Nov 5`.

### MEJORA-D4 — Confirmación de color de vela gatillo en `T1` (`#vela4-color-contra`)
- **Evidencia observada:**
  - `2026-12-16 14:10` (`-$46.30`): compra `T1 Long` sobre vela roja cayendo desde techo extremo mientras `TEMA9` aún mantenía pendiente positiva por rezago.
  - `2026-11-16 09:35:32` (`-$58.80`): venta `T1 Short` sobre vela verde enorme subiendo (`5` barras al SL, `MAE $61.25 / MFE $1.25`).
- **Hipótesis para A/B Test (`v5.5`):** Exigir vela de cierre a favor de la dirección (`Close[0] > Open[0]` en Long, `Close[0] < Open[0]` en Short) al disparar `T1`.

### MEJORA-D5 — Enfriamiento ampliado para Relevos tardíos `T4+` (y evaluar `T3+`)
- **Código exacto:** [`RelayCooldownBars = 3`](../Strategies/Tick610/Tick610_DumboES.cs#L193) y [`OnBarUpdate()`](../Strategies/Tick610/Tick610_DumboES.cs#L357-L365).
- **Propuesta de Carlos (`2026-11-16 13:35:47` `T4 -$25.05`, `2026-11-17 10:44:03` `T4 -$18.80`, y `2026-11-20 14:32:12` `T4 -$25.05`):** Dar `4–5` barras de descanso (en lugar de `3`) específicamente a partir de `T4` en adelante (en los tres días `T1–T3` cobraron positivos y `T4` tropezó tras 3 barras de descanso; revisar además tasa de acierto de `T3` en el cubo).
- **Hipótesis para A/B Test (`v5.5`):** Comparar `RelayCooldownBars = 3` en `T2–T3` vs `4–5` barras en `T4+` (o `T3+`).

---

## 2. `Tick610_CascadaVegaES` (`v9.0` → futura `v9.1`)

### MEJORA-C1 — 5ta barra de confirmación y color de vela en `Ratchet` (`#vela5-color-contra` / `#vela4-color-contra`)
- **Evidencia observada:**
  - `#vela5-color-contra` en la auditoría acumulada de Octubre mostró `11` campañas con `18.2%` WR, PF `0.40` y `-$153.40` netos (y en el cubo global acumulado alcanzó `26` campañas / `-$420.80` netos / PF `0.25`); en Noviembre sumaron `11/09`, `11/11`, `11/12`, `11/13`, `2026-11-20` (`09:37:23 -$42.60`, `14:36:30 -$55.10`, vs excepción `10:29:41 +$21.20`), y **`2026-11-23` (`11:53:54`, `-$65.10`, `MFE $1.25 / MAE $31.25`)** donde una sola bala con `#vela5-color-contra` + `#midline-en-contra` superó `DailyLossLimit -$65.00` y bloqueó la estrategia por el resto del día.
  - `#vela4-color-contra` registró pérdidas como `2026-12-10` (`-$65.10`), `2026-12-16` (`-$23.80`), `2026-12-18 (Playback 09:57:14)` (`-$40.10`), `2026-11-16` (`09:38:03 -$47.60` y `10:35:01 -$23.80`), y `2026-11-17` (`12:36:17 -$52.60`, vela 4 roja envolvente + vela 5 roja + Midline `-0.0419`), frente a excepciones como `2026-10-26` (`+$14.90`) y `2026-12-18 (12:11:25 +$13.70)`.
- **Nota de auditoría gráfica:** En `Calculate.OnBarClose`, NinjaTrader dibuja la flecha de ejecución sobre la barra `N+1` (apertura siguiente), mientras la vela gatillo evaluada por código es la barra `N`.
- **Hipótesis para A/B Test (`v9.1`):** Comparar exigir `5ta` barra y regla estricta propuesta por Carlos (`barra 4` **Y** `barra 5` ambas del color a favor — rechazar si barra 4 OR barra 5 es contraria), verificando primero cuántos `#trade-perfecto` actuales cumplen tener ambas velas del mismo color.
  - *Caso clave de calibración (`2026-11-24 09:57:29`, `+$126.15`, `MFE $108.75`, `#trade-perfecto` `#regla-ok`):* Tanto la barra 4 como la barra 5 fueron verdes, pero la barra 5 cerró ya por encima de la `Midline` (`~7224` vs `~7222`); por tanto, al pasar el gatillo a barra 5 en `v9.1` será indispensable flexibilizar [`RatchetRequireOriginZoneOnly`](../Strategies/Tick610/Tick610_CascadaVegaES.cs#L1511) (hasta `Banda 1.75`) y [`RatchetMaxSeparationPercent`](../Strategies/Tick610/Tick610_CascadaVegaES.cs#L1474) (`47.5% → ~60–65%`) para no descartar ganadores con recorrido libre hasta `Upper/Lower 3.5`.

### MEJORA-C2 — Proximidad peligrosa a la Midline (`#midline-cerca` vs `#midline-en-contra`)
- **Evidencia observada:**
  - Trades con `#midline-en-contra` suave pero con espacio libre sí pagaron (`2026-09-30 +$88.65`, `2026-10-30 +$83.65`, `2026-11-12 14:22:20 +$21.20` con `midlineDistTicks: +5.6tk` y pendiente `+0.0379`).
  - La fuga real aparece cuando el disparo queda **pegado a la Midline** (`#midline-cerca`, `<= 3.5–4tk`): `0%` WR (`-$80.25` en el cubo analítico + `2026-12-16 -$16.30` a `+1.6tk` + `2026-11-13 14:36:18 -$12.55` con `midlineDistTicks: +3.5tk` y pendiente `-0.0193`).
- **Hipótesis para A/B Test (`v9.1`):** Exigir distancia mínima libre en ticks hasta la Midline (`> 3–4tk`) antes de disparar en `Ratchet`.

### MEJORA-C3 — Umbral mínimo adverso antes de ejecutar `AbortoCuna` (`#aborto-cuna-perjudico`)
- **Código exacto:** [`Tick610_CascadaVegaES.cs#L2925-L2944`](../Strategies/Tick610/Tick610_CascadaVegaES.cs#L2925-L2944) (Long) y [`#L3651-L3670`](../Strategies/Tick610/Tick610_CascadaVegaES.cs#L3651-L3670) (Short).
- **Evidencia observada:** Los `AbortoCuna` perjudiciales (`2026-10-29`, `2026-12-11`, y **`2026-12-18 Playback 11:21:43` `-$6.30`**) cortaron ruido minúsculo de exactamente **`3.0 ticks` (`0.75 pts`)** antes de volar al blanco (`12/18` corrió de `7350.50` a `7365+`), mientras que los abortos salvadores ocurrían con retrocesos de `10–13+ ticks`. Adicionalmente, el `2026-12-18 (09:57:14)` salió por `AbortoCuna` a `14–16 ticks` (`7275.25`, pegado al piso estructural en `~7273.00`) antes de rebotar hasta `7287.00`.
- **Hipótesis para A/B Test (`v9.1`):** En lugar de `Close[0] < entryPrice` (1 tick en contra ya habilita el aborto), exigir un retroceso mínimo adverso (ej. `>= 5–6 ticks`) para filtrar el ruido normal del nacimiento del trade.

### MEJORA-C4 — `RatchetMaxSlTicks = 24` dejando el SL delante del Swing (`#sl-bajo-swing`)
- **Código exacto:** [`RatchetMaxSlTicks = 24`](../Strategies/Tick610/Tick610_CascadaVegaES.cs#L291).
- **Evidencia observada:** `2026-12-14 12:41` (`-$30.05`): el swing estaba a `28tk` y el tope fijo de `24tk` colocó el SL por delante del doble techo/suelo estructural.
- **Hipótesis para A/B Test (`v9.1`):** Evaluar si conviene descartar setups cuya separación al swing supere `24tk` o ampliar ligeramente el tope estructural cuando el swing quede justo en `25–28tk`.

### MEJORA-C5 — Fuga de *income* en `C2` (`Exit_Ratchet_TechoMidline` + BE Global con colchón tras MFE alto)
- **Código exacto:** [`ActivateRatchetGlobalBreakEven()`](../Strategies/Tick610/Tick610_CascadaVegaES.cs#L2503-L2530) y salida [`Exit_Ratchet_TechoMidline`](../Strategies/Tick610/Tick610_CascadaVegaES.cs#L3758-L3799).
- **Qué ocurre:** Tras cobrar `C1` (`+18tk`), `C2` deja su SL con colchón detrás de la entrada y, si avanza hasta `MFE` gigante sin llegar a Fase Choke/Lower 3.5, `Exit_Ratchet_TechoMidline` puede terminar sacando `C2` en negativo por encima/debajo de la entrada, diluyendo casi toda la ganancia de `C1`.
- **Evidencia observada (`2026-11-10 09:40:45`):** `Ratchet SHORT` alcanzó **`MFE $56.25` (`+45 ticks` por contrato)**; `C1` cobró `+18tk` (`+$21.20`), pero `C2` salió en `7535.25` (`-12tk` = `-$16.30`) por `TechoMidline`, dejando una jugada de `+45 ticks` en apenas **`+$4.90` netos**.
- **Hipótesis para A/B Test (`v9.1`):** Cuando el precio ya caminó muy a favor (ej. `MFE >= +32..+36tk`) o conquistó Banda `1.75`, mover el piso protector de `C2` al menos a **Break-Even real (`+0/+2tk`)** o trailing escalonado para no devolver un movimiento ganador hasta pérdida.

### PROPUESTA-C7 — Nueva Idea de Repotencialización: "Extremo a Extremo del Canal Grande" (2 contratos)
- **Planteamiento de Carlos (`2026-12-18`):** Capturar giros fuertes desde fuera del Canal Grande `3.5` hacia el extremo opuesto del mismo Canal Grande, con estas reglas base en estudio:
  1. **Swing obligatorio por fuera del Canal Grande `3.5`** (`Swing Low < Lower 3.5` o `Swing High > Upper 3.5`).
  2. **Confirmación a `4` barras** con la **última vela del color adecuado** a favor (verde Long / roja Short).
  3. **Ubicación macro de `EMA 200`:** Por fuera del canal pequeño (`1.75`) o por fuera del canal grande (`3.5`).
  4. **SL inicial en el Swing** (evaluar vs tope actual `RatchetMaxSlTicks = 24`).
  5. **TP objetivo en el extremo contrario del Canal Grande (`Upper 3.5` / `Lower 3.5`)**, operando `2` contratos con TP escalonado distinto por contrato + SL dinámico.
- **Por qué hoy `Ratchet v9.0` se pierde casos así:** En [`EvaluateAs3_Ratchet_Long()`](../Strategies/Tick610/Tick610_CascadaVegaES.cs#L1474-L1517), si en la barra 4 el precio ya cruzó la `Midline` (`RatchetRequireOriginZoneOnly = true`) o se despegó más de `47.5%` del ancho del canal (`RatchetMaxSeparationPercent`), el disparo queda descartado.
- **Casos visuales acumulados (buenos y trampas):**
  - ✅ **Positivo `2026-12-18 (SIM 10:34–10:39 AM)`:** `Swing Low 7300.25` afuera de `Lower 3.5`, `EMA 200` (`7295–7297`) completamente afuera debajo de `Lower 3.5`, 4ta vela verde → subió hasta `Upper 3.5` (`7319.50+`).
  - ✅ **Positivo contra `EMA 200` `2026-12-18 (SIM 09:53:59 AM)`:** `Swing High` afuera de `Upper 3.5` (`7291.50`), `EMA 200` debajo de `Lower 3.5`, 4ta vela roja fuerte, **`ADX < 25`** y panel Pendiente cruzando `< 0.15` → desplome completo hasta `Lower 3.5` (`~7271.50`, ~`+64tk`).
  - ✅ **Positivo contra `EMA 200` `2026-12-18 (SIM 10:30:55 AM)`:** `Swing High` afuera de `Upper 3.5`, 4ta vela roja fuerte cayendo hacia `Midline`, panel Pendiente ya `< 0.15`, pero **`ADX ~28–29`** (> 25, bajando de `~31`) → igual llegó a `Lower 3.5` (`10:34 AM`). *(Nota clave: un filtro rígido `ADX < 25` lo habría bloqueado).*
  - ❌ **Trampa / Comparativo `2026-12-18 (SIM 09:56–09:58 AM)`:** `Swing Low ~7271.50` afuera de `Lower 3.5`, pero `EMA 200` (`7271.73`) solo fuera del canal `1.75` (pegada a `Lower 3.5`), pendiente de canal negativa (`-0.0687`), velas en rojo, **`ADX` caliente en pico** y rebote débil que falló sin llegar al canal superior.
  - ❌ **4 Picos Falsos en contra de `EMA 200` `2026-12-18 (SIM 10:51–11:13 AM)`:** Con `EMA 200` muy por debajo de `Lower 3.5` y canal alcista, los 4 Swing Highs por encima de `Upper 3.5` (`10:51`, `10:55`, `11:02`, `11:13`) mostraron barra 4 roja en el arranque pero **ninguno alcanzó `Lower 3.5`** (`10:52:49`: **`ADX ~34–35`** desde `~38` y panel Pendiente aún verde `> 0.15`; `11:03`: `ADX ~34`). Sugiere que `ADX` caliente (`>= 32–34`) + panel Pendiente verde filtran mejor estas trampas que un corte rígido en `25`.

### CONFIG-C6 — Evaluación horaria / `UseTier1LunchCutoff`
- **Código exacto:** [`UseTier1LunchCutoff`](../Strategies/Tick610/Tick610_CascadaVegaES.cs#L358).
- **Estado actual:** Apagado intencionalmente durante el muestreo para recopilar data real de la tarde. Al cerrar las pruebas de Sep–Dic, revisar el cubo **Por Hora del Día** de `CascadaVega v9.0` para decidir si se activa o se mantiene por horario.

---

## 3. Mejoras Transversales NinjaTrader 8 (`Dumbo v5.5` y `CascadaVega v9.1`)

- **Limpiar etiqueta gigante en gráfica (`DisplayName`):** Sobrescribir `DisplayName` en ambas estrategias para mostrar solo el nombre corto / versión (o `""`) en el panel de la gráfica y evitar la línea larga con decenas de parámetros, rutas locales (`inbox`) y URL (`http://localhost:3000/api/ingest`).
- **Experimento A/B `Trading hours` (`CME US Index Futures RTH` vs `ETH`):** Todo el muestreo `Sep–Dic 2026` de `v5.4` y `v9.0` se corrió en **`CME US Index Futures RTH`** (por eso en días con gap nocturno fuerte como `2026-11-23` y `2026-11-24`, `EMA 200` y `Keltner 52` arrancan desfasados a las `09:30`). Al iniciar pruebas de **`Dumbo v5.5` y `CascadaVega v9.1`** (ya con `BUG-D2` corregido), comparar rendimiento de **`ETH` (24h)** vs **`RTH`** para evitar saltos de apertura sin contaminar el puerto antes de RTH.

---

## 4. `TradingJournalWeb` (Mejoras UX pendientes "para después")

1. **Selector de granularidad en gráfico `PnL por Día`:** Permitir cambiar la vista del gráfico entre **`Día | Semana | Mes | Q | Semestre | Año`** (igual que ya existe en el Cubo Analítico por Tiempo).

---

## 5. Cierre Fase 1 — `Tick610_DumboES v7.0` (Validado en Strategy Analyzer)

Validación trimestral completa en `MES 12-26` (`09/15/2026 -> 12/11/2026`, `Tick 610`, comisión `$1.30/trade`, `Order fill resolution: Standard`):

| Corrida / Variante | Archivo CSV | Trades | PnL Neto | WR | PF | Max DD | Veredicto |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :--- |
| **1. Base (`v5.4`)** | `NinjaTrader Grid 2026-12-22 08-55 PM.csv` | 155 | `+$2,092.25` | `60.0%` | `2.18` | `-$198.25` | Línea base |
| **2. `v6.1` completa** (MFE + Cap 36tk + T4+ 5b) | `NinjaTrader Grid 2026-12-22 09-00 PM.csv` | 151 | `+$1,904.95` | `60.9%` | `2.10` | `-$278.20` | Descartada (`-$187.30`) |
| **3. `BUG-D1` + `T4+ 5b`** | `NinjaTrader Grid 2026-12-22 09-05 PM.csv` | 152 | `+$2,103.65` | `60.5%` | `2.20` | `-$198.25` | Superada por `MaxRelayTicket=3` |
| **3B. `MaxRelayTicket = 3` (`RTH`, `BandaAzul175`)** | `NinjaTrader Grid 2026-12-22 09-15 PM.csv` | **143** | **`+$2,124.10`** | **`61.5%`** | **`2.28`** | **`-$198.25`** | **GANADORA → Defaults `v7.0`** |
| **4. `ETH` (`MaxRelayTicket = 3`)** | `NinjaTrader Grid 2026-12-22 09-20 PM.csv` | 124 | `+$1,545.05` | `58.1%` | `1.99` | `-$345.10` | Descartada (`-$579.05` vs `RTH`) |
| **5. `BandaGrande35` (`RTH`, `MaxRelayTicket = 3`)** | `NinjaTrader Grid 2026-12-22 09-26 PM.csv` | 78 | `+$1,032.35` | `55.1%` | `2.07` | `-$235.50` | Descartada (`-$1,091.75` vs `BandaAzul175`) |

- **Configuración definitiva de `Tick610_DumboES v7.0`:**
  - `DisplayName` limpio (`Dumbo v7.0`), panel superior **`00. Laboratorio / Switches A-B`** con los 7 switches agrupados (`MaxRelayTicket = 3`, `RelayLateCooldownBars = 5`, `FreezeCountersOutsideRth = false`, `EnableT1MfeLock = false`, `RelayMaxSlTicks = 0`, `T1MaxTemaSlope = 0.0`, `RequireT1TriggerCandleColor = false`).
  - `BUG-D1` corregido (`TP` identificado estrictamente por `ExitName`), sesión **`RTH`** y gatillo **`BandaAzul175`**.
- **Siguiente paso:** Pasar `Tick610_DumboES v7.0` por Strategy Analyzer para confirmar paridad exacta (`+$2,124.10` en `MES 12-26`) y luego iniciar **Fase 2: `Tick610_CascadaVegaES`** en la próxima sesión.


---

## 6. Cierre Fase 2A — `Tick610_CascadaVegaES v10.0` (2026-12-25)

### Matriz A/B en Strategy Analyzer (`MES 12-26`, `2026-09-15 -> 2026-12-11`, RTH, `$1.30`/lado)
- **Base `v9.0` (`Off_BaseV90`, `UseTier1LunchCutoff = true`):** `71` campañas (`121` patas) | `54.9%` WR | PF `1.76` | `+$723.95` | MaxDD `-$256.15`
- **Prueba 1A (`Last2Candles_V3V4`):** `43` campañas (`70` patas) | PF `1.43` | `+$236.50` | MaxDD `-$298.20` *(descartada: cortó 8 ganadores grandes donde V3 pausó)*
- **Prueba 1B (`WaitBar5_V4V5` solo):** `29` campañas (`46` patas) | `55.2%` WR | PF `3.74` (`3.60` patas) | `+$687.70` | MaxDD `-$124.20`
- **Prueba 1C (`+ AllowMiddleZone = true`, `MaxSep = 65%`):** `51` campañas (`86` patas) | PF `2.13` | `+$735.70` | MaxDD `-$153.10`
- **Prueba 1D (`+ PreMidline = 4tk`, `RoomBand35 = 24tk`):** `41` campañas (`68` patas) | PF `2.74` | `+$785.35` | MaxDD `-$169.85`
- **Prueba 1E (`+ SL en Midline = true`):** `41` campañas (`69` patas) | PF `2.22` | `+$621.55` *(descartada: mató retests válidos del Swing)*
- **Prueba 2A (`+ C1 TP Banda Azul 1.75`, `MfeBE = false`):** `40` campañas (`67` patas) | `52.5%` WR | PF `3.72` | `+$1,096.65` | MaxDD `-$156.10`
- **Prueba 2B (`+ MfeBE = true`):** `40` campañas (`67` patas) | PF `3.55` | `+$969.15` *(descartada: ahogó corredores en BE)*
- **Prueba 2C (`RoomBand35 = 20tk`):** `43` campañas (`72` patas) | `53.5%` WR | PF `3.69` | `+$1,151.40` | MaxDD `-$145.45`
- **Ganadora Oficial `v10.0` (`2C + AbortoCuna = false`):** **`40` campañas (`68` patas) | `65.0%` WR (`66.2%` patas) | PF `4.93` (`4.69` patas) | `+$1,447.85` | MaxDD `-$110.35`**

### Validación Completa de Trimestre (`2026-09-15 -> 2026-12-24`: `MES 12-26` + `MES 03-27`)
- **`Tick610_CascadaVegaES v10.0` (`MES 03-27` `12/14 -> 12/24`):** `-$156.80` (vs Base `v9.0` `-$69.65`)
- **Combinado `CascadaVega v10.0` (`09/15 -> 12/24`):** **`46` campañas (`79` patas) | `60.9%` WR (`60.8%` patas) | PF `3.12` (`3.04` patas) | `+$1,291.05` | MaxDD `-$156.80`** (vs Base `v9.0` `+$654.30`, PF `1.57`, MaxDD `-$256.15`)
- **Portafolio Combinado (`Dumbo v7.0` 1 MES `+$2,340.65` + `CascadaVega v10.0` 2 MES `+$1,291.05`):** **`+$3,631.70` USD netos**

### Cambios Sellados en `Tick610_CascadaVegaES.cs` (`v10.0`)
- `STRATEGY_VERSION = "10.0"`, `RATCHET_GROUP_NAME = "06. As 3: Ratchet v10.0"`, etiquetas UI, botón WPF, Journal Exporter y logs `[CASCADA_VEGA v10.0 | ...]` actualizados.
- Defaults oficiales en `SetDefaults`:
  - `RatchetCandleConfirmMode = WaitBar5_V4V5`
  - `RatchetAllowMiddleZone = true`
  - `RatchetMaxSeparationOverridePct = 65.0`
  - `RatchetMinPreMidlineTicks = 4.0`
  - `RatchetMinRoomToBand35Ticks = 20.0`
  - `RatchetUseMidlineSlInMiddleZone = false`
  - `RatchetC1TpAtBand175 = true`
  - `RatchetC1MfeBeEnabled = false`
  - `RatchetAbortoCunaEnabled = false` (movido a `00. Laboratorio / Switches A-B` orden `9` para paridad visual de switches)
- **Siguiente sesión (Fase 2B):** Repotencialización **`PROPUESTA-C7`** (Extremo a Extremo del Canal Grande `3.5` -> `3.5` opuesta).

---

## 7. Cierre Fase 2B Parte 1 — `Tick610_CascadaVegaES v10.1` Congelada (`3` Contratos Moderno)

### Matriz A/B de Fase 2B Parte 1 (`MES 12-26`, `2026-09-15 -> 2026-12-11`, RTH)
| Prueba / Switch | Archivo CSV | Patas / Camps | PnL Neto | PF (Camp) | Max DD | Veredicto |
| :--- | :--- | :---: | :---: | :---: | :---: | :--- |
| **Base `v10.0` (`2` Ctos)** | `NinjaTrader Grid 2026-12-25 05-56 PM.csv` | 68 / 40 | `+$1,447.85` | `4.93` | `-$110.35` | Referencia `2C` |
| **Viejo `3` Ctos (`Tranca`)** | `NinjaTrader Grid 2026-12-25 06-22 PM.csv` | 76 / 41 | `+$1,867.55` | `3.82` | `-$154.25` | Superado |
| **Prueba 1: Opción A (`C2 -> Choke`, comm `$1.90`)** | `NinjaTrader Grid 2026-12-25 06-52 PM.csv` | 68 / 40 | `+$1,330.80` | `4.28` (legs) | `-$114.55` | **Descartada** (`-$76.25` neto real en `C2`) |
| **Prueba 2: `MEJORA-C5` (`C2 BE+2tk @ 32tk`)** | `NinjaTrader Grid 2026-12-25 06-58 PM.csv` | 71 / - | `+$1,305.20` | `3.99` (legs) | `-$110.35` | **Descartada** (ahorca retests `11/16`, `12/04`) |
| **Prueba 3: `3` Ctos Moderno (`1.75 + 3.5 + Choke`)** | `NinjaTrader Grid 2026-12-25 07-00 PM.csv` | **93 / 39** | **`+$2,341.60`** | **`5.26`** | **`-$146.55`** | **GANADORA → Estándar `v10.1`** |
| **Prueba 4: Escudo `3er` Cto solo día `>$0`** | `NinjaTrader Grid 2026-12-25 07-05 PM.csv` | 68 / 40 | `+$1,447.85` | `4.93` | `-$110.35` | **Descartada** (anula el `3er` Cto en Trade 1) |

### Validación Completa de Trimestre (`v10.1` Estándar — `Contracts = 3`, `RatchetModern3ContractsMode = true`)
- **`MES 03-27` (`12/14/2026 -> 12/24/2026`):** [`NinjaTrader Grid 2026-12-25 07-11 PM.csv`](../ReportesTrades/NinjaTrader%20Grid%202026-12-25%2007-11%20PM.csv) → `5` campañas (`15` patas) | `-$235.75` *(liquidez navideña; `12/18` ganó `+$124.85`)*.
- **Combinado `Sep 15 -> Dec 24` (`3` Ctos Moderno `v10.1`):** **`44` campañas (`108` patas) | `59.1%` WR camp (`59.3%` patas) | PF `3.31` | `+$2,105.85` | MaxDD `-$235.75`** (`+$814.80` / `+63%` arriba de `2` contratos `+$1,291.05`).
- **`v10.1` Congelada con switches descartados (`10`, `11`, `13`) eliminados de la UI** y `Contracts = 3` como estándar oficial antes de diseñar **Fase 2B Parte 2 (`PROPUESTA-C7`: Extremo a Extremo `3.5 -> 3.5`)**.

---

## 8. Auditoría Fase 2B Parte 2 — `PROPUESTA-C7` (`As 5: Extremo a Extremo` Contra `EMA 200` — Descartada)

### Resultados en Strategy Analyzer (`MES 12-26`, `2026-09-15 -> 2026-12-11`, RTH, `As 5` aislado en `1` contrato)
- **Prueba A (`4` velas, `ADX <= 32`, `BE+2tk en Midline`, Target `Banda 3.5`):** [`NinjaTrader Grid 2026-12-25 07-36 PM.csv`](../ReportesTrades/NinjaTrader%20Grid%202026-12-25%2007-36%20PM.csv) → `83` trades | `51.8%` WR (`36` salidas BE `+$1.20`) | PF `0.62` | **`-$375.40`** | MaxDD `-$385.45`
- **Prueba B (`WaitBar5 V4+V5`, `ADX Bajando`, sin BE Midline, Target `Banda 1.75`):** [`NinjaTrader Grid 2026-12-25 07-39 PM.csv`](../ReportesTrades/NinjaTrader%20Grid%202026-12-25%2007-39%20PM.csv) → `29` trades | `34.5%` WR (`10/29`) | PF `0.57` | **`-$275.20`** | MaxDD `-$289.55`
- **Conclusión y Decisión:** Operar giros sistemáticos **contra `EMA 200`** destruye expectativa matemática (`PF ~0.60`), confirmando que el blindaje macro de `EMA 200` en `Ratchet` es la regla correcta. Se revierte `Tick610_CascadaVegaES.cs` limpiamente a **`cascada-v10.1`** congelada.


---

## 9. Estudio Año Completo 2026 & Sellado `Tick610_CascadaVegaES v10.2` (2026-12-26)

### Validación Anual 2026 (`01/02/2026 -> 12/23/2026`: `MES 03-26`, `06-26`, `09-26`, `12-26`, `03-27`, RTH, `$1.30`/lado)
| Variante probada | Campañas (Legs) | WR | PnL Neto | PF | MaxDD Anual | Veredicto |
| :--- | :---: | :---: | :---: | :---: | :---: | :--- |
| **Base `v10.1` (`11=F, 13=F`)** | 131 (311) | 46.6% | `+$1,630.70` | 1.51 | `-$747.40` | Referencia anterior |
| **`11=T, 13=F`** *(Pendiente Midline = 0.0)* | 81 (167) | 45.7% | `+$1,059.15` | 1.70 | `-$615.50` | **Descartada** (recorta a la mitad `Q4`: `+$2,094 -> +$1,057`) |
| **`11=F, 13=T`** *(Estricto V4 antes Midline)* | 107 (251) | 45.8% | `+$1,127.45` | 1.40 | `-$1,092.20` | **Descartada** (mata `5` ganadoras en `Q3`: `-$322 -> -$685`) |
| **`11=T, 13=T`** *(Ambos activos)* | 56 (100) | 41.1% | `+$72.50` | 1.06 | `-$853.75` | **Descartada** (se contradicen en timing) |
| **`Exc_CruceParcialV4`** *(Open V4 antes Midline)* | 125 (295) | 45.6% | `+$1,380.25` | 1.43 | `-$930.80` | **Descartada** |
| **`Exc_TrenV1aV4` → Sellada `v10.2`** | **125 (295)** | **46.4%** | **`+$1,631.50`** | **1.54** | `-$832.90` | **OFICIAL `v10.2`** (`Q4 +$2,252.30`, PF `4.07`, MaxDD `-$172.80`) |

### Cambios Sellados en `Tick610_CascadaVegaES v10.2`
- Removidos switches experimentales descartados (`RatchetBlockOppositeMidlineEnabled`, `RatchetMidlineSlopeTolerance`, `Estricto_AntesDeMidline`, `Excepcion_CruceParcialV4` y `RatchetBar4MidlineModeEnum`).
- Switch `11` simplificado a booleano oficial **`RatchetBar4TrenV1aV4Enabled = true`** (`11. Exigir Tren V1..V4 si Barra 4 Cruza Midline`): en modo `WaitBar5_V4V5`, si Barra 4 cruzó `keltnerBig.Midline[0]`, exige tren limpio `V1..V4` del mismo color (eliminó entradas sucias como `11/20 -$93.90` y `12/15 -$93.90` conservando `11/17 +$163.60`, `11/04 +$126.10`, `10/01 +$86.10`).

### Diagnóstico Abierto ("Elefante en la Habitación": `Q1–Q3 -$620.80` vs `Q4 +$2,252.30`)
1. **Asimetría `Ratchet Long` vs `Ratchet Short` en `Q1–Q3`:** `Ratchet Long` cerró `-$24.75` (`26` camps, `42.3%`), mientras **`Ratchet Short` perdió `-$601.15` (`34` camps, `35.3%`, incluyendo `12` de los `16` Stop-Loss completos de `-$93.90`)**.
2. **Franja `10:00 – 10:30 AM` en `Q1–Q3`:** `38` campañas (`34.2%` WR) perdieron **`-$568.20`** (vs `+$429.35` en `Q4`).
3. **`8` perdedoras tras `MFE >= $22.50` (`+18tk`) en `Q1–Q3`:** el precio recorrió `+16` a `+28` ticks a favor antes de revertirse sin tocar `Banda 1.75` o cayendo en `Asfixia`/`SwingPrematuro`.

---

## 10. Estudio Año Completo 2026 & Sellado `Tick610_DumboES v7.1` (2027-01-01)

### Matriz A/B Anual 2026 (`01/02/2026 -> 12/31/2026`: `MES 03-26`, `06-26`, `09-26`, `12-26`, `03-27`, RTH, `$1.30`/lado)
| Variante probada | Trades (G/P) | WR % | PnL Neto | PF | MaxDD Anual | Calmar | Veredicto |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| **Base `v7.0` (`Original`)** | 431 (197/234) | 45.7% | `+$1,944.70` | 1.30 | `-$1,215.25` | 1.60x | Referencia base (`Q1-Q3 -$837.85`, `Q4 +$2,782.55`) |
| **`Tanda 1` (`8=T, 9=$30`) → Sellada `v7.1`** | **439 (229/210)** | **52.2%** | **`+$2,209.30`** | **1.37** | **`-$656.70`** | **3.36x** | **OFICIAL `v7.1`** (`Q1-Q3 -$290.65`, `Q3 +$91.50`, `Q4 +$2,499.95`) |
| `Tanda 1` (`8=T, 9=$35`) | 436 (221/215) | 50.7% | `+$2,176.95` | 1.36 | `-$711.65` | 3.06x | Superada por `$30` |
| `Tanda 2` (`11=T`: `T2/T3` SL en `3.5`) | 425 (-/-) | 43.5% | `+$1,810.00` | 1.29 | `-$1,081.45` | 1.67x | **Descartada** (ahorca `7` ganadoras en `Q4` por besos a `3.5`) |
| `Tanda 2B` (`13=T, 14=$15, 15=$0`) | 416 (-/-) | 44.7% | `+$1,655.45` | 1.27 | `-$1,123.95` | 1.47x | **Descartada** (corta en BE retests naturales) |
| `Tanda 3` (`16=T, 17=$40`) | 446 (213/233) | 47.8% | `+$1,811.45` | 1.28 | `-$990.50` | 1.83x | **Descartada** |
| `Tanda 3_30` (`16=T, 17=$30`) | 464 (236/228) | 50.9% | `+$2,039.30` | 1.32 | `-$852.30` | 2.39x | Superó al Original (`T2/T3 +$478.30`), debajo de `Tanda 1` |
| `Combo_30` (`8=T, 9=$30` + `16=T, 17=$30`) | 472 (252/220) | 53.4% | `+$1,968.90` | 1.31 | `-$642.50` | 3.06x | **Descartada** (canibaliza `T1` en `Q4`: `+$1,808.65` vs `+$2,093.60`) |

### Cambios Sellados en `Tick610_DumboES v7.1`
- Promovido a estándar oficial (`08. Opción B: Salto Escalonado de Stop Loss`): **`EnableT1BlueBandMfeTrail = true`**, **`T1BlueBandMfeTriggerDollars = 30.0`**, **`T1BlueBandBufferTicks = 1`** (muda el trailing SL de `T1` desde `Midline` hacia `Banda Azul 1.75` tras tocar `$30` MFE en MES).
- Eliminados los switches experimentales descartados (`11..17`: `EnableRelayOuterBandSl`, `RelayOuterBandBufferTicks`, `EnableRelayMfeProtection`, `RelayMfeTriggerDollars`, `RelayMfeFloorDollars`, `EnableSecondaryT1ReducedTp`, `SecondaryT1TpDollars`) y sus contadores/helpers auxiliares.
- **Próxima Iteración Pendiente:** Diseño desde cero (**Esqueleto Estructural**) de la **Mejora #3 ("Dumbo Precoz": 1ra vela flotando fuera de Banda Azul `1.75` con `EMA 200` + `Midline` inclinadas)**.
