#!/usr/bin/env python3
"""Analiza una campaña F2 a partir de resultados.csv y rtt.csv."""
import argparse
from pathlib import Path

import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt
import pandas as pd


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directorio', type=Path, help='Directorio del experimento')
    args = parser.parse_args()
    carpeta = args.directorio
    datos = pd.read_csv(carpeta / 'resultados.csv', sep=';')
    rtt = pd.read_csv(carpeta / 'rtt.csv', sep=';')
    salida = carpeta / 'analisis'
    salida.mkdir(exist_ok=True)

    # Validar los datos y conservar el CSV original sin cambios.
    if datos['id'].isna().any() or datos['id'].duplicated().any():
        raise ValueError('Hay identificadores vacíos o duplicados.')
    if len(rtt) != 3 or set(rtt['delay_ms']) != {0, 10, 40}:
        raise ValueError('Se esperaban los tres escenarios de NetEm.')
    if rtt['rtt_medido_ms'].duplicated().any():
        raise ValueError('Los RTT medidos deben distinguir los escenarios.')
    exitos = datos['exito'].astype(str).str.lower()
    if not exitos.isin(['true', 'false']).all():
        raise ValueError('Valores inesperados en la columna exito.')
    validos = datos.loc[exitos.eq('true')].copy()
    validos = validos.merge(
        rtt[['rtt_objetivo_ms', 'rtt_medido_ms']],
        left_on='rtt_ms_medido', right_on='rtt_medido_ms',
        how='left', validate='many_to_one')
    if validos['rtt_objetivo_ms'].isna().any():
        raise ValueError('Hay RTT sin correspondencia en rtt.csv.')
    es_handshake = validos['modo'].eq('handshake')
    if (validos.loc[es_handshake, 'latencia_http_ms'].notna().any()
            or validos.loc[~es_handshake, 'handshake_ms'].notna().any()):
        raise ValueError('Las métricas HTTP y handshake deben estar separadas.')
    validos['tiempo_ms'] = validos['latencia_http_ms'].where(
        ~es_handshake, validos['handshake_ms'])
    if validos['tiempo_ms'].isna().any() or (validos['tiempo_ms'] < 0).any():
        raise ValueError('Hay tiempos inválidos en observaciones exitosas.')

    claves = ['rtt_objetivo_ms', 'rtt_ms_medido', 'modo', 'tls']
    grupos = validos.groupby(claves)['tiempo_ms']
    estadisticas = grupos.agg(
        n='size', media='mean', mediana='median',
        p95=lambda s: s.quantile(.95),
        q1=lambda s: s.quantile(.25), q3=lambda s: s.quantile(.75),
        desviacion='std', minimo='min', maximo='max').reset_index()
    esperadas = {(r, m, t) for r in (0, 20, 80)
                 for m in ('nueva', 'reutilizada', 'handshake')
                 for t in ('tls12', 'tls13')}
    reales = set(zip(estadisticas.rtt_objetivo_ms, estadisticas.modo,
                     estadisticas.tls))
    if reales != esperadas or len(estadisticas) != 18 or (estadisticas.n < 30).any():
        raise ValueError('Campaña incompleta: se requieren 18 series con al menos 30 observaciones válidas.')
    estadisticas.to_csv(salida / 'estadisticas.csv', sep=';', index=False, float_format='%.6f')

    comparacion = estadisticas.pivot(
        index=['rtt_objetivo_ms', 'rtt_ms_medido', 'modo'],
        columns='tls', values='mediana').reset_index()
    comparacion = comparacion.rename(columns={'tls12': 'mediana_tls12_ms', 'tls13': 'mediana_tls13_ms'})
    comparacion['delta_ms'] = comparacion.mediana_tls12_ms - comparacion.mediana_tls13_ms
    comparacion['reduccion_pct'] = 100 * comparacion.delta_ms / comparacion.mediana_tls12_ms.replace(0, float('nan'))
    comparacion.to_csv(salida / 'comparacion_tls.csv', sep=';', index=False, float_format='%.6f')

    protocolos = [('tls12', 'TLS 1.2'), ('tls13', 'TLS 1.3')]
    modos = [('handshake', 'Handshake'), ('nueva', 'Conexión nueva'),
             ('reutilizada', 'Conexión reutilizada')]

    def curvas(ax, modo, titulo):
        for tls, etiqueta in protocolos:
            s = estadisticas[(estadisticas.modo == modo) & (estadisticas.tls == tls)].sort_values('rtt_ms_medido')
            x, y = s.rtt_ms_medido, s.mediana
            ax.errorbar(x, y, yerr=[y-s.q1, s.q3-y], marker='o', capsize=4, label=etiqueta)
        ax.set(title=titulo, xlabel='RTT efectivo (ms)', ylabel='Tiempo (ms)')
        ax.grid(alpha=.25)
        ax.legend()

    def guardar(fig, nombre):
        fig.tight_layout()
        fig.savefig(salida / nombre, dpi=200, bbox_inches='tight')
        plt.close(fig)

    fig, ax = plt.subplots(figsize=(8, 5))
    curvas(ax, 'handshake', 'Handshake TLS — mediana y rango intercuartílico')
    guardar(fig, 'handshake.png')

    fig, axes = plt.subplots(1, 2, figsize=(12, 5))
    for ax, (modo, titulo) in zip(axes, modos[1:]):
        curvas(ax, modo, titulo)
    fig.suptitle('Latencia HTTP — mediana y rango intercuartílico')
    guardar(fig, 'latencia_http.png')

    fig, axes = plt.subplots(3, 3, figsize=(12, 10))
    for i, (modo, titulo) in enumerate(modos):
        for j, objetivo in enumerate((0, 20, 80)):
            ax = axes[i, j]
            s = validos[(validos.modo == modo) & (validos.rtt_objetivo_ms == objetivo)]
            ax.boxplot([s.loc[s.tls.eq(t), 'tiempo_ms'] for t, _ in protocolos])
            ax.set_xticks([1, 2], [p[1] for p in protocolos])
            ax.set(title=f'{titulo} | RTT {s.rtt_ms_medido.iloc[0]:.3f} ms', ylabel='Tiempo (ms)')
            ax.grid(axis='y', alpha=.25)
    fig.suptitle('Distribución de las observaciones válidas')
    guardar(fig, 'distribucion.png')

    fig, ax = plt.subplots(figsize=(9, 5))
    for i, (modo, titulo) in enumerate(modos):
        s = comparacion[comparacion.modo.eq(modo)].sort_values('rtt_objetivo_ms')
        ax.bar([j + (i-1)*.25 for j in range(3)], s.delta_ms, width=.25, label=titulo)
    etiquetas = rtt.sort_values('rtt_objetivo_ms').rtt_medido_ms
    ax.set_xticks(range(3), [f'{v:.3f} ms' for v in etiquetas])
    ax.axhline(0, color='black', linewidth=.8)
    ax.set(title='Diferencia entre medianas: TLS 1.2 − TLS 1.3', xlabel='RTT efectivo', ylabel='Diferencia (ms)')
    ax.legend()
    ax.grid(axis='y', alpha=.25)
    guardar(fig, 'diferencias_tls.png')

    print(f'Observaciones válidas: {len(validos)}')
    print(f'Observaciones fallidas: {len(datos)-len(validos)}')
    print(f'Condiciones: {len(estadisticas)}')
    print(comparacion.to_string(index=False, float_format=lambda x: f'{x:.3f}'))
    print(f'Archivos generados en: {salida}')


if __name__ == '__main__':
    main()
