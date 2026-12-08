const domainSelector = document.querySelector('#domainFolder');
if (domainSelector) {
    const classGroups = domainSelector.form.querySelectorAll('.project-classes fieldset');
    function showDomainClasses() {
        for (const group of classGroups) {
            const active = group.dataset.domain === domainSelector.value;
            group.hidden = !active;
            group.disabled = !active;
        }
    }
    domainSelector.addEventListener('change', showDomainClasses);
    window.addEventListener('pageshow', showDomainClasses);
    showDomainClasses();
}
