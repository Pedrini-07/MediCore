/*
 * Dashboard (RF-31, RF-32, CU-11): dibuja con Chart.js las gráficas cuyos datos manda el servidor.
 *
 * Esta pantalla NO calcula nada. Cada <canvas data-grafica="..."> trae en JSON los valores ya calculados por DashboardService, los
 * mismos que se ven en las cifras y en la tabla de la página (riesgo R4: una cifra, una sola fuente). Aquí solo se decide cómo dibujarlos.
 *
 * Los colores no están escritos aquí: se leen de las variables --mc-graf-* de site.css, para que la paleta viva en un solo lugar.
 * Si Chart.js no cargó, la página sigue siendo útil porque las cifras y la tabla dicen lo mismo; solo se oculta el marco vacío.
 */
(function () {
  'use strict';

  const lienzos = document.querySelectorAll('canvas[data-grafica]');
  if (lienzos.length === 0) {
    return;
  }

  if (typeof Chart === 'undefined') {
    lienzos.forEach(function (lienzo) { lienzo.parentElement.hidden = true; });
    return;
  }

  const estilos = getComputedStyle(document.documentElement);
  const variable = function (nombre) { return estilos.getPropertyValue(nombre).trim(); };

  const tinta = variable('--mc-tinta');
  const tintaSuave = variable('--mc-tinta-suave');
  const superficie = variable('--mc-superficie');
  const rejilla = variable('--mc-graf-rejilla');
  const eje = variable('--mc-graf-eje');

  // Cada serie llega con un ROL (principal, secundario, apagado); aquí se traduce al color de site.css.
  const colores = {
    principal: variable('--mc-graf-principal'),
    secundario: variable('--mc-graf-secundario'),
    apagado: variable('--mc-graf-apagado'),
  };

  const singulares = { citas: 'cita', unidades: 'unidad', camas: 'cama' };
  const formato = new Intl.NumberFormat('es-MX');

  // Quien pidió "reducir movimiento" en su sistema no ve animaciones.
  const sinMovimiento = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;

  Chart.defaults.font.family = getComputedStyle(document.body).fontFamily;
  Chart.defaults.font.size = 13;
  Chart.defaults.color = tintaSuave;
  // Se cambia solo la duración: reemplazar todo el objeto de animación borra valores que Chart.js necesita (y rompe los tooltips).
  if (sinMovimiento) {
    Chart.defaults.animation = false;
  } else {
    Chart.defaults.animation.duration = 350;
  }

  /* ----- Colores ----- */

  function luminancia(hex) {
    const numero = parseInt(hex.slice(1), 16);
    const canales = [(numero >> 16) & 255, (numero >> 8) & 255, numero & 255].map(function (valor) {
      const c = valor / 255;
      return c <= 0.03928 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4);
    });
    return 0.2126 * canales[0] + 0.7152 * canales[1] + 0.0722 * canales[2];
  }

  /** El texto que va DENTRO de una barra es blanco u oscuro, el que contraste más con el color de relleno. */
  function tintaSobre(hex) {
    const l = luminancia(hex);
    const contrasteConBlanco = 1.05 / (l + 0.05);
    const contrasteConTinta = (l + 0.05) / (luminancia(tinta) + 0.05);
    return contrasteConBlanco >= contrasteConTinta ? '#ffffff' : tinta;
  }

  /** Un tono más claro del mismo color: así la barra "responde" cuando el puntero pasa por encima. */
  function aclarar(hex) {
    const numero = parseInt(hex.slice(1), 16);
    const mezcla = function (canal) { return Math.round(canal + (255 - canal) * 0.18); };
    const rojo = mezcla((numero >> 16) & 255);
    const verde = mezcla((numero >> 8) & 255);
    const azul = mezcla(numero & 255);
    return '#' + [rojo, verde, azul].map(function (c) { return c.toString(16).padStart(2, '0'); }).join('');
  }

  /* ----- Valores escritos en las barras ----- */

  /*
   * Escribe el número de cada barra: al final de la barra (barras sueltas) o dentro del segmento (barra apilada), y solo si cabe.
   * Un número que no cabe no se recorta: se omite, porque el mismo valor está en las cifras, en la tabla y en el tooltip.
   */
  const valoresEnLasBarras = {
    id: 'valoresEnLasBarras',
    afterDatasetsDraw: function (grafica) {
      const ctx = grafica.ctx;
      const apilada = grafica.options.scales.x.stacked === true;

      ctx.save();
      ctx.font = '600 12px ' + Chart.defaults.font.family;
      ctx.textBaseline = 'middle';

      grafica.data.datasets.forEach(function (serie, i) {
        if (!grafica.isDatasetVisible(i)) {
          return;
        }

        grafica.getDatasetMeta(i).data.forEach(function (barra, j) {
          const valor = serie.data[j];
          const texto = formato.format(valor);

          if (apilada) {
            if (!valor) {
              return;
            }
            const ancho = Math.abs(barra.x - barra.base);
            if (ctx.measureText(texto).width + 16 > ancho) {
              return;
            }
            ctx.fillStyle = serie.tintaInterior;
            ctx.textAlign = 'center';
            ctx.fillText(texto, (barra.x + barra.base) / 2, barra.y);
          } else {
            ctx.fillStyle = tinta;
            ctx.textAlign = 'left';
            ctx.fillText(texto, barra.x + 6, barra.y);
          }
        });
      });

      ctx.restore();
    },
  };

  /* ----- Construcción de cada gráfica ----- */

  function recortar(texto, maximo) {
    return texto.length > maximo ? texto.slice(0, maximo - 1) + '…' : texto;
  }

  function construir(lienzo) {
    const datos = JSON.parse(lienzo.dataset.grafica);
    const apilada = datos.apilada === true;
    const unidadSingular = singulares[datos.unidad] || datos.unidad;

    const series = datos.series.map(function (serie) {
      const color = colores[serie.color];
      return {
        label: serie.nombre,
        data: serie.valores,
        backgroundColor: color,
        hoverBackgroundColor: aclarar(color),
        tintaInterior: tintaSobre(color),
        // En la barra apilada cada segmento es su propio bloque, separado por un hueco del color de la superficie (no por un borde).
        borderColor: superficie,
        borderWidth: apilada ? 2 : 0,
        borderSkipped: apilada ? false : 'start',
        borderRadius: apilada ? 4 : { topRight: 4, bottomRight: 4 },
        maxBarThickness: apilada ? 28 : 22,
        categoryPercentage: 0.8,
        barPercentage: apilada ? 1 : 0.9,
      };
    });

    new Chart(lienzo, {
      type: 'bar',
      data: { labels: datos.etiquetas, datasets: series },
      plugins: [valoresEnLasBarras],
      options: {
        indexAxis: 'y',
        responsive: true,
        maintainAspectRatio: false,
        layout: { padding: { right: 8 } },
        interaction: { mode: 'index', axis: 'y', intersect: false },
        scales: {
          x: {
            stacked: apilada,
            beginAtZero: true,
            grace: apilada ? 0 : '12%',
            grid: { color: rejilla, lineWidth: 1 },
            border: { display: false },
            ticks: { precision: 0, maxTicksLimit: 6, callback: function (valor) { return formato.format(valor); } },
          },
          y: {
            stacked: apilada,
            display: !apilada,
            grid: { display: false },
            border: { color: eje },
            ticks: {
              autoSkip: false,
              color: tinta,
              // En una pantalla angosta caben menos letras; el nombre completo siempre está en el tooltip y en la tabla.
              callback: function (valor) { return recortar(this.getLabelForValue(valor), this.chart.width < 480 ? 16 : this.chart.width < 700 ? 26 : 40); },
            },
          },
        },
        plugins: {
          // Una sola serie no necesita leyenda (el título de la sección ya dice qué se grafica); con dos o más, siempre.
          legend: {
            display: datos.series.length > 1,
            position: 'bottom',
            align: 'start',
            labels: { usePointStyle: true, pointStyle: 'rectRounded', boxWidth: 10, boxHeight: 10, padding: 16, color: tintaSuave },
          },
          tooltip: {
            backgroundColor: tinta,
            titleColor: '#ffffff',
            bodyColor: '#ffffff',
            padding: 10,
            cornerRadius: 8,
            usePointStyle: true,
            boxWidth: 14,
            callbacks: {
              // El título es el nombre completo (las etiquetas largas se recortan en el eje). En la barra de camas no hay título.
              title: function (items) { return apilada ? '' : items[0].label; },
              // El valor va primero y el nombre de la serie después.
              label: function (item) {
                const valor = item.parsed.x;
                const unidad = valor === 1 ? unidadSingular : datos.unidad;
                const texto = formato.format(valor) + ' ' + unidad;
                return datos.series.length > 1 ? texto + ' · ' + item.dataset.label : texto;
              },
              labelPointStyle: function () { return { pointStyle: 'line', rotation: 0 }; },
              labelColor: function (item) {
                return { borderColor: item.dataset.backgroundColor, backgroundColor: item.dataset.backgroundColor };
              },
            },
          },
        },
      },
    });
  }

  lienzos.forEach(construir);
})();
