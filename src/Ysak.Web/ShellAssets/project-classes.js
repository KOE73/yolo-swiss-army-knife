const domain = document.querySelector('#domainFolder');
if (domain) {
    const newDomain = domain.form.querySelectorAll('[data-domain-name]');
    const name = domain.form.querySelector('#domainName');
    function updateDomainName() {
        const creating = domain.value === '';
        for (const field of newDomain) field.hidden = !creating;
        name.disabled = !creating;
        name.required = creating;
    }
    domain.addEventListener('change', updateDomainName);
    window.addEventListener('pageshow', updateDomainName);
    updateDomainName();
}
