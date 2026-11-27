// Formulario "Registrar consulta": agregar cajas de diagnóstico, contar caracteres de las notas y evitar el doble envío.
// Todo es una ayuda: el formulario funciona sin este archivo (trae tres cajas) y ConsultaService vuelve a revisar todo en el servidor.
(function () {
  "use strict";

  var formulario = document.getElementById("formulario-consulta");
  if (!formulario) {
    return;
  }

  // --- Diagnósticos: botón "Agregar otro diagnóstico" ---
  var lista = document.getElementById("lista-diagnosticos");
  var botonAgregar = document.getElementById("agregar-diagnostico");

  if (lista && botonAgregar) {
    var maximo = parseInt(lista.getAttribute("data-maximo"), 10) || 10;

    var cajas = function () {
      return lista.querySelectorAll("input[name='Diagnosticos']");
    };

    var actualizarBoton = function () {
      botonAgregar.disabled = cajas().length >= maximo;
    };

    botonAgregar.addEventListener("click", function () {
      var existentes = cajas();
      if (existentes.length === 0 || existentes.length >= maximo) {
        return;
      }

      var nueva = existentes[0].cloneNode(false); // copia solo la caja (sin su valor ni su id)
      nueva.value = "";
      nueva.removeAttribute("id");
      nueva.removeAttribute("autofocus");
      nueva.setAttribute("aria-label", "Diagnóstico " + (existentes.length + 1));

      lista.appendChild(nueva);
      nueva.focus();
      actualizarBoton();
    });

    actualizarBoton();
  }

  // --- Notas: contador "n / máximo" ---
  var notas = document.getElementById("Notas");
  var contador = document.getElementById("contador-notas");

  if (notas && contador) {
    var actualizarContador = function () {
      // Igual que en el servidor, un salto de línea cuenta como un solo carácter.
      var largo = notas.value.replace(/\r\n/g, "\n").length;
      contador.textContent = largo + " / " + notas.maxLength;
    };

    notas.addEventListener("input", actualizarContador);
    actualizarContador();
  }

  // --- Evitar el doble clic: un segundo envío chocaría con el primero ---
  formulario.addEventListener("submit", function () {
    var boton = formulario.querySelector("button[type='submit']");
    if (boton) {
      boton.disabled = true;
    }
  });
})();
