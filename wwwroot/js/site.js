(function () {
    // Filtro de pesquisa das tabelas (equivalente à barra "Pesquisar..." do Imob).
    document.querySelectorAll("[data-filtro-tabela]").forEach(function (input) {
        var tabela = document.querySelector(input.dataset.filtroTabela);
        if (!tabela) return;
        input.addEventListener("input", function () {
            var termo = input.value.trim().toLowerCase();
            tabela.querySelectorAll("tbody tr[data-busca]").forEach(function (linha) {
                linha.hidden = termo !== "" && linha.dataset.busca.indexOf(termo) === -1;
            });
        });
    });

    // Preenche os campos do modal de edição a partir dos data-* do botão que o abriu.
    document.querySelectorAll("[data-preenche-modal]").forEach(function (modal) {
        modal.addEventListener("show.bs.modal", function (ev) {
            var origem = ev.relatedTarget;
            if (!origem) return;
            modal.querySelectorAll("[data-campo]").forEach(function (campo) {
                var valor = origem.dataset[campo.dataset.campo] || "";
                if (campo.type === "checkbox") campo.checked = valor === "true";
                else campo.value = valor;
            });
        });
    });

    document.querySelectorAll("form[data-confirmar]").forEach(function (form) {
        form.addEventListener("submit", function (ev) {
            if (!window.confirm(form.dataset.confirmar)) ev.preventDefault();
        });
    });
})();
